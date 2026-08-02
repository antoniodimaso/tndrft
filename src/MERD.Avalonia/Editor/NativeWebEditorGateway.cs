using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Avalonia.Services;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Editor.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Avalonia.Editor;

/// <summary>
/// Adapter between the platform-neutral editor gateway and Avalonia NativeWebView.
/// Tiptap only exchanges versioned JSON messages with this class.
/// </summary>
public sealed class NativeWebEditorGateway(IErrorHandler errors, TiptapDocumentMapper mapper) : IPageEditorGateway, IDisposable
{
    private const int MaxEditorMessageCharacters = 16 * 1024 * 1024;
    private const int MaxPendingMessages = 1_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Queue<EditorEnvelope> _pending = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _snapshotRequests = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private NativeWebView? _webView;
    private PageContent? _currentPage;
    private MerdProject? _currentProject;
    private bool _ready;
    private bool _disposed;

    public bool IsAttached => _webView is not null;
    public event EventHandler? ContentChanged;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<EditorDefinitionsChangedEventArgs>? DefinitionsChanged;
    public event EventHandler<EditorDictionaryEntryActivatedEventArgs>? DictionaryEntryActivated;
    public event EventHandler<EditorPluginMessageEventArgs>? PluginMessageReceived;

    public void Attach(NativeWebView webView, Uri editorUri)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(webView);
        ArgumentNullException.ThrowIfNull(editorUri);

        DetachWebView();
        _webView = webView;
        _ready = false;
        _webView.WebMessageReceived += OnWebMessageReceived;
        _webView.NavigationCompleted += OnNavigationCompleted;
        _webView.Source = editorUri;
    }

    public void ShowPage(PageContent page, MerdProject project)
    {
        _currentPage = page;
        _currentProject = project;
        Send(new EditorEnvelope(EditorMessageTypes.LoadDocument, mapper.CreateLoadPayload(page, project)));
    }

    public void Clear()
    {
        _currentPage = null;
        _currentProject = null;
        Send(new EditorEnvelope(EditorMessageTypes.Clear));
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !_ready || _webView is null || _currentPage is null)
        {
            return;
        }

        var requestId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_snapshotRequests.TryAdd(requestId, completion))
        {
            throw new InvalidOperationException("Could not create an editor snapshot request.");
        }

        try
        {
            await SendCoreAsync(new EditorEnvelope(
                EditorMessageTypes.RequestSnapshot,
                new JsonObject { ["requestId"] = requestId }));
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        finally
        {
            _snapshotRequests.TryRemove(requestId, out _);
        }
    }

    public void Focus() => Send(new EditorEnvelope(EditorMessageTypes.Focus));

    public void InsertImage(ImageBlock image)
    {
        if (_currentProject is null) return;
        Send(new EditorEnvelope(EditorMessageTypes.InsertImage, mapper.CreateImagePayload(image, _currentProject)));
    }

    public void InsertMath(MathBlock math)
        => Send(new EditorEnvelope(EditorMessageTypes.InsertMath, new JsonObject { ["node"] = mapper.ToNode(math) }));

    public void InsertInlineMath(string latex)
        => Send(new EditorEnvelope(
            EditorMessageTypes.InsertInlineMath,
            new JsonObject { ["latex"] = latex }));

    public void InsertDrawing(DrawingBlock drawing)
        => Send(new EditorEnvelope(EditorMessageTypes.InsertDrawing, new JsonObject { ["node"] = mapper.ToNode(drawing) }));

    public void InsertDefinition(DefinitionBlock definition)
        => Send(new EditorEnvelope(EditorMessageTypes.InsertDefinition, new JsonObject { ["node"] = mapper.ToNode(definition) }));

    public void InsertPluginBlock(PluginBlock block)
    {
        if (_currentProject is null) return;
        Send(new EditorEnvelope(
            EditorMessageTypes.InsertPluginBlock,
            mapper.CreatePluginBlockPayload(block, _currentProject)));
    }

    public void InsertPluginInline(PluginInlineContent content)
    {
        if (_currentProject is null) return;
        Send(new EditorEnvelope(
            EditorMessageTypes.InsertPluginInline,
            mapper.CreatePluginInlinePayload(content, _currentProject)));
    }

    public void SetDictionaryEntries(IReadOnlyList<EditorDictionaryEntry> entries)
    {
        var items = new JsonArray();
        foreach (var entry in entries)
        {
            items.Add(new JsonObject
            {
                ["blockId"] = entry.BlockId.ToString("D"),
                ["term"] = entry.Term
            });
        }

        Send(new EditorEnvelope(EditorMessageTypes.SetDictionary, new JsonObject { ["entries"] = items }));
    }

    public void FocusDefinition(Guid blockId)
        => Send(new EditorEnvelope(
            EditorMessageTypes.FocusDefinition,
            new JsonObject { ["blockId"] = blockId.ToString("D") }));

    public void ExecuteCommand(string command, object? argument = null)
    {
        if (TryExecuteNativeClipboardCommand(command))
        {
            return;
        }

        var payload = new JsonObject { ["command"] = command };
        if (argument is not null)
        {
            payload["argument"] = JsonSerializer.SerializeToNode(argument, JsonOptions);
        }
        Send(new EditorEnvelope(EditorMessageTypes.ExecuteCommand, payload));
    }

    private bool TryExecuteNativeClipboardCommand(string command)
    {
        var manager = _webView?.TryGetCommandManager();
        if (manager is null)
        {
            return false;
        }

        switch (command)
        {
            case "cut": manager.Cut(); return true;
            case "copy": manager.Copy(); return true;
            case "paste": manager.Paste(); return true;
            default: return false;
        }
    }

    public void SetZoom(double zoomFactor)
        => Send(new EditorEnvelope(EditorMessageTypes.SetZoom, new JsonObject { ["zoomFactor"] = zoomFactor }));

    public void SendPluginMessage(string pluginId, string messageType, JsonNode? payload = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        Send(new EditorEnvelope(EditorMessageTypes.PluginMessage, new JsonObject
        {
            ["pluginId"] = pluginId,
            ["messageType"] = messageType,
            ["data"] = payload?.DeepClone()
        }));
    }

    public void SetTheme(IReadOnlyDictionary<string, string> colors)
    {
        var payload = new JsonObject();
        foreach (var (key, value) in colors)
        {
            payload[key] = value;
        }

        Send(new EditorEnvelope(EditorMessageTypes.SetTheme, payload));
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            errors.Report(new InvalidOperationException("The embedded Tiptap editor could not be loaded."), "load editor");
        }
    }

    private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        var body = e.Body;
        if (string.IsNullOrWhiteSpace(body))
        {
            errors.Report(new InvalidDataException("The embedded editor sent an empty message."), "process editor message");
            return;
        }
        if (body.Length > MaxEditorMessageCharacters)
        {
            errors.Report(
                new InvalidDataException("The embedded editor message exceeds the allowed size."),
                "process editor message");
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ProcessWebMessage(body);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ProcessWebMessage(body));
        }
    }

    private void ProcessWebMessage(string body)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<EditorEnvelope>(body, JsonOptions)
                ?? throw new InvalidDataException("The editor sent an empty message.");
            if (envelope.Version != EditorProtocol.CurrentVersion)
            {
                throw new InvalidDataException(
                    $"Unsupported editor protocol version {envelope.Version}; expected {EditorProtocol.CurrentVersion}.");
            }

            switch (envelope.Type)
            {
                case EditorMessageTypes.Ready:
                    _ready = true;
                    FlushPending();
                    break;

                case EditorMessageTypes.ContentChanged:
                    if (ApplyContent(envelope.Payload))
                    {
                        ApplyStatus((envelope.Payload as JsonObject)?["status"]);
                        CompleteSnapshot(envelope.Payload);
                    }
                    break;

                case EditorMessageTypes.Dirty:
                    if (IsCurrentPage(envelope.Payload))
                    {
                        ContentChanged?.Invoke(this, EventArgs.Empty);
                        ApplyStatus((envelope.Payload as JsonObject)?["status"]);
                    }
                    break;

                case EditorMessageTypes.StatusChanged:
                    ApplyStatus(envelope.Payload);
                    break;

                case EditorMessageTypes.DictionaryChanged:
                    ApplyDefinitions(envelope.Payload);
                    break;

                case EditorMessageTypes.DictionaryEntryActivated:
                    ApplyDictionaryEntryActivation(envelope.Payload);
                    break;

                case EditorMessageTypes.PluginMessage:
                    ApplyPluginMessage(envelope.Payload);
                    break;

                case EditorMessageTypes.Error:
                    var errorPayload = envelope.Payload as JsonObject;
                    var message = errorPayload?["message"]?.GetValue<string>() ?? "Unknown Tiptap error.";
                    var stack = errorPayload?["stack"]?.GetValue<string>();
                    var pluginId = errorPayload?["pluginId"]?.GetValue<string>();
                    errors.Report(
                        new InvalidOperationException(string.IsNullOrWhiteSpace(stack) ? message : $"{message}{Environment.NewLine}{stack}"),
                        string.IsNullOrWhiteSpace(pluginId) ? "Tiptap editor" : $"Tiptap plug-in '{pluginId}'");
                    break;
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            errors.Report(exception, "process editor message");
        }
    }

    private bool ApplyContent(JsonNode? payload)
    {
        if (_currentPage is null || payload is not JsonObject objectPayload)
        {
            return false;
        }

        var pageIdText = objectPayload["pageId"]?.GetValue<string>();
        if (!Guid.TryParse(pageIdText, out var pageId) || pageId != _currentPage.Id)
        {
            // A delayed message from a previously displayed page must never overwrite
            // the page that is currently selected in the desktop shell.
            return false;
        }

        mapper.ApplyTiptapDocument(objectPayload["document"], _currentPage);
        PublishCurrentPageDefinitions();
        return true;
    }

    private bool IsCurrentPage(JsonNode? payload)
    {
        if (_currentPage is null || payload is not JsonObject objectPayload)
        {
            return false;
        }

        return Guid.TryParse(objectPayload["pageId"]?.GetValue<string>(), out var pageId)
            && pageId == _currentPage.Id;
    }

    private void PublishCurrentPageDefinitions()
    {
        if (_currentPage is null)
        {
            return;
        }

        var definitions = DocumentDictionaryIndex.EnumerateDefinitions(_currentPage.Blocks)
            .Select(definition => new EditorDefinitionSnapshot(
                definition.Id,
                DocumentDictionaryIndex.NormalizeDisplayTerm(definition.Term),
                definition.PlainText))
            .Where(definition => definition.Term.Length != 0)
            .ToArray();

        DefinitionsChanged?.Invoke(
            this,
            new EditorDefinitionsChangedEventArgs(_currentPage.Id, definitions));
    }

    private void ApplyDefinitions(JsonNode? payload)
    {
        if (_currentPage is null || payload is not JsonObject objectPayload)
        {
            return;
        }

        if (!Guid.TryParse(objectPayload["pageId"]?.GetValue<string>(), out var pageId) ||
            pageId != _currentPage.Id)
        {
            return;
        }

        var definitions = new List<EditorDefinitionSnapshot>();
        if (objectPayload["definitions"] is JsonArray items)
        {
            foreach (var item in items.OfType<JsonObject>())
            {
                if (!Guid.TryParse(item["blockId"]?.GetValue<string>(), out var blockId))
                {
                    continue;
                }

                var term = item["term"]?.GetValue<string>()?.Trim();
                if (string.IsNullOrWhiteSpace(term))
                {
                    continue;
                }

                definitions.Add(new EditorDefinitionSnapshot(
                    blockId,
                    term,
                    item["content"]?.GetValue<string>()?.Trim() ?? string.Empty));
            }
        }

        DefinitionsChanged?.Invoke(this, new EditorDefinitionsChangedEventArgs(pageId, definitions));
    }

    private void ApplyPluginMessage(JsonNode? payload)
    {
        if (payload is not JsonObject value)
        {
            throw new InvalidDataException("The editor sent an invalid plug-in message.");
        }

        var pluginId = value["pluginId"]?.GetValue<string>();
        var messageType = value["messageType"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(messageType))
        {
            throw new InvalidDataException("The editor sent an incomplete plug-in message.");
        }

        PluginMessageReceived?.Invoke(this, new EditorPluginMessageEventArgs(
            pluginId,
            messageType,
            value["data"]?.DeepClone()));
    }

    private void ApplyDictionaryEntryActivation(JsonNode? payload)
    {
        var blockIdText = (payload as JsonObject)?["blockId"]?.GetValue<string>();
        if (Guid.TryParse(blockIdText, out var blockId))
        {
            DictionaryEntryActivated?.Invoke(this, new EditorDictionaryEntryActivatedEventArgs(blockId));
        }
    }

    private void ApplyStatus(JsonNode? payload)
    {
        if (payload is null) return;
        try
        {
            if (payload is JsonObject statusPayload && statusPayload.TryGetPropertyValue("pageId", out var pageIdNode))
            {
                var pageIdText = pageIdNode?.GetValue<string>();
                if (_currentPage is null)
                {
                    if (!string.IsNullOrWhiteSpace(pageIdText)) return;
                }
                else if (!Guid.TryParse(pageIdText, out var pageId) || pageId != _currentPage.Id)
                {
                    return;
                }
            }

            var status = payload.Deserialize<EditorStatus>(JsonOptions);
            if (status is null) return;
            var zoom = (payload as JsonObject)?["zoomFactor"]?.GetValue<double?>() ?? 1d;
            StatusChanged?.Invoke(this, new EditorStatusChangedEventArgs(
                status.WordCount,
                status.CharacterCount,
                zoom,
                status.CanUndo,
                status.CanRedo,
                status.Bold,
                status.Italic,
                status.Underline,
                status.Strike,
                status.ParagraphRole,
                status.Alignment,
                status.FontFamily,
                status.FontSize,
                status.Foreground,
                status.Highlight));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            errors.Report(exception, "read editor status", notifyUser: false);
        }
    }

    private void CompleteSnapshot(JsonNode? payload)
    {
        var requestId = (payload as JsonObject)?["requestId"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(requestId) && _snapshotRequests.TryRemove(requestId, out var completion))
        {
            completion.TrySetResult(true);
        }
    }

    private void Send(EditorEnvelope envelope)
    {
        if (_disposed) return;
        if (!_ready || _webView is null)
        {
            if (envelope.Type is not EditorMessageTypes.Focus)
            {
                if (_pending.Count >= MaxPendingMessages)
                {
                    _pending.Dequeue();
                    errors.Report(
                        new InvalidOperationException("The editor pending-message queue reached its limit."),
                        "queue editor message",
                        notifyUser: false);
                }
                _pending.Enqueue(envelope);
            }
            return;
        }

        Forget(SendCoreAsync(envelope), envelope.Type);
    }

    private async Task SendCoreAsync(EditorEnvelope envelope)
    {
        await _sendLock.WaitAsync();
        try
        {
            var json = JsonSerializer.Serialize(envelope, JsonOptions);
            var script = $"window.merdHost && window.merdHost.receive({json});";
            var webView = _webView;
            if (webView is not null)
            {
                await webView.InvokeScript(script);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async void Forget(Task task, string messageType)
    {
        try
        {
            await task;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors.Report(exception, $"send '{messageType}' to editor", notifyUser: false);
        }
    }

    private void FlushPending()
    {
        while (_ready && _pending.TryDequeue(out var envelope))
        {
            Forget(SendCoreAsync(envelope), envelope.Type);
        }
    }

    private void DetachWebView()
    {
        if (_webView is null) return;
        _webView.WebMessageReceived -= OnWebMessageReceived;
        _webView.NavigationCompleted -= OnNavigationCompleted;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DetachWebView();
        _pending.Clear();
        foreach (var completion in _snapshotRequests.Values)
        {
            completion.TrySetCanceled();
        }
        _snapshotRequests.Clear();
        _webView = null;
    }
}
