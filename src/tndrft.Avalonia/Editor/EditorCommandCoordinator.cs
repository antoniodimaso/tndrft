using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using tndrft.Application.Abstractions;
using tndrft.Domain.Styling;
using tndrft.Editor.Contracts;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;

namespace tndrft.Avalonia.Editor;


internal sealed class EditorCommandCoordinator(
    IErrorHandler errors,
    EditorWebViewLifecycle lifecycle,
    Action<EditorEnvelope> send,
    Action<Task, string> track,
    Func<EditorPendingInsertion, Task> sendInsertion)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Queue<EditorPendingInsertion> _deferredInsertions = new();
    private JsonObject? _themePayload;

    public JsonObject? ThemePayload => _themePayload?.DeepClone().AsObject();

    public void Clear()
        => _deferredInsertions.Clear();

    public bool TryDequeueDeferred(out EditorPendingInsertion insertion)
        => _deferredInsertions.TryDequeue(out insertion!);

    public IReadOnlyList<EditorPendingInsertion> CaptureDeferredInsertions()
        => _deferredInsertions.ToArray();

    public void RestoreDeferredInsertions(IReadOnlyList<EditorPendingInsertion> insertions)
    {
        _deferredInsertions.Clear();
        foreach (var insertion in insertions) _deferredInsertions.Enqueue(insertion);
    }

    public void Focus()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Focus);
            return;
        }
        FocusNativeEditor();
        send(new EditorEnvelope(EditorMessageTypes.Focus));
    }

    public void InsertContent(
        JsonObject node,
        JsonObject? assets,
        EditorInsertionPlacement placement,
        int generation)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var nodeCopy = node.DeepClone().AsObject();
            var assetsCopy = assets?.DeepClone().AsObject();
            Dispatcher.UIThread.Post(() => InsertContent(nodeCopy, assetsCopy, placement, generation));
            return;
        }

        var insertion = new EditorPendingInsertion(
            node.DeepClone().AsObject(),
            assets?.DeepClone().AsObject(),
            placement,
            generation);
        if (!lifecycle.IsReady || lifecycle.WebView is null)
        {
            if (_deferredInsertions.Count >= 32)
            {
                var exception = new InvalidOperationException(
                    "The editor is still loading and cannot accept another insertion. No queued insertion was discarded.");
                errors.Report(exception, "queue editor insertion");
                throw exception;
            }
            _deferredInsertions.Enqueue(insertion);
            return;
        }

        FocusNativeEditor();
        track(sendInsertion(insertion), EditorMessageTypes.InsertContent);
    }

    public void ExecuteCommand(EditorCommand command)
    {
        var payload = ToProtocolCommand(command);
        ExecuteProtocolCommand(payload.Command, payload.Argument);
    }

    public void ExecutePluginCommand(string command, object? argument)
        => ExecuteProtocolCommand(command, argument);

    internal static EditorCommandPayload ToProtocolCommand(EditorCommand command) => command switch
    {
        EditorCommand.Perform action => new(action.Action switch
        {
            EditorAction.Undo => "undo",
            EditorAction.Redo => "redo",
            EditorAction.Cut => "cut",
            EditorAction.Copy => "copy",
            EditorAction.Paste => "paste",
            EditorAction.SelectAll => "selectAll",
            EditorAction.ToggleBold => "toggleBold",
            EditorAction.ToggleItalic => "toggleItalic",
            EditorAction.ToggleUnderline => "toggleUnderline",
            EditorAction.ToggleStrikethrough => "toggleStrike",
            EditorAction.AlignLeft => "alignLeft",
            EditorAction.AlignCenter => "alignCenter",
            EditorAction.AlignRight => "alignRight",
            EditorAction.ToggleBulletList => "toggleBulletList",
            EditorAction.ToggleOrderedList => "toggleOrderedList",
            _ => throw new ArgumentOutOfRangeException(nameof(command), action.Action, "Unknown editor action.")
        }),
        EditorCommand.SetFontFamily font => new("setFontFamily", JsonValue.Create(font.Family)),
        EditorCommand.SetFontSize font => new("setFontSize", JsonValue.Create(font.Points)),
        EditorCommand.SetParagraphRole { Role: ParagraphRole.Code } =>
            throw new ArgumentException("The editor sets code blocks through a separate operation.", nameof(command)),
        EditorCommand.SetParagraphRole paragraph =>
            new("setParagraphRole", JsonValue.Create(TiptapStructureMapper.RoleName(paragraph.Role))),
        EditorCommand.SetTextColor color => new("setColor", JsonValue.Create(color.Color)),
        EditorCommand.SetHighlight { Color: null } => new("unsetHighlight"),
        EditorCommand.SetHighlight highlight => new("setHighlight", JsonValue.Create(highlight.Color)),
        _ => throw new ArgumentException("Unknown editor command.", nameof(command))
    };

    private void ExecuteProtocolCommand(string command, object? argument)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ExecuteProtocolCommand(command, argument));
            return;
        }
        FocusNativeEditor();
        if (TryExecuteNativeClipboardCommand(command)) return;

        var payload = new EditorCommandPayload(
            command,
            argument is JsonNode json ? json : JsonSerializer.SerializeToNode(argument, JsonOptions)).ToJson();
        send(new EditorEnvelope(EditorMessageTypes.ExecuteCommand, payload));
    }

    public void SetZoom(double zoomFactor)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SetZoom(zoomFactor));
            return;
        }
        send(new EditorEnvelope(EditorMessageTypes.SetZoom, new JsonObject { ["zoomFactor"] = zoomFactor }));
    }

    public void SetTheme(
        IReadOnlyDictionary<string, string> colors,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> pluginColors)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var copy = new Dictionary<string, string>(colors, StringComparer.Ordinal);
            var pluginCopy = pluginColors.ToDictionary(
                plugin => plugin.Key,
                plugin => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>)plugin.Value.ToDictionary(
                    surface => surface.Key,
                    surface => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(surface.Value, StringComparer.Ordinal),
                    StringComparer.Ordinal),
                StringComparer.Ordinal);
            Dispatcher.UIThread.Post(() => SetTheme(copy, pluginCopy));
            return;
        }

        var payload = new JsonObject();
        foreach (var (key, value) in colors) payload[key] = value;
        var plugins = new JsonObject();
        foreach (var (pluginId, surfaces) in pluginColors)
        {
            var surfacePayload = new JsonObject();
            foreach (var (surfaceId, slots) in surfaces)
            {
                var colorsPayload = new JsonObject();
                foreach (var (slotId, value) in slots) colorsPayload[slotId] = value;
                surfacePayload[surfaceId] = colorsPayload;
            }
            plugins[pluginId] = surfacePayload;
        }
        payload["plugins"] = plugins;
        _themePayload = payload.DeepClone().AsObject();
        send(new EditorEnvelope(EditorMessageTypes.SetTheme, payload));
    }

    private bool TryExecuteNativeClipboardCommand(string command)
    {
        var manager = lifecycle.WebView?.TryGetCommandManager();
        if (manager is null) return false;

        switch (command)
        {
            case "cut": manager.Cut(); return true;
            case "copy": manager.Copy(); return true;
            case "paste": manager.Paste(); return true;
            default: return false;
        }
    }

    private void FocusNativeEditor()
        => lifecycle.WebView?.Focus();
}
