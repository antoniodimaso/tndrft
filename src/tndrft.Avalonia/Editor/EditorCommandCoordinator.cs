using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using tndrft.Application.Abstractions;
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

    public void ExecuteCommand(string command, object? argument)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ExecuteCommand(command, argument));
            return;
        }
        FocusNativeEditor();
        if (TryExecuteNativeClipboardCommand(command)) return;

        var payload = new EditorCommandPayload(
            command,
            argument is null ? null : JsonSerializer.SerializeToNode(argument, JsonOptions)).ToJson();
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
