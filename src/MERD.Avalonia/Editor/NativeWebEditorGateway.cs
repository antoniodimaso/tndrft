using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Avalonia.Services;
using MERD.Domain;
using MERD.Domain.Documents;
using MERD.Editor.Contracts;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Avalonia.Editor;

/// <summary>
/// Adapter between the platform-neutral editor gateway and Avalonia NativeWebView.
/// Tiptap only exchanges versioned JSON messages with this class.
/// </summary>
public sealed class NativeWebEditorGateway(IErrorHandler errors, TiptapDocumentMapper mapper) : IPageEditorGateway, IDisposable
{
    private const int MaxPendingMessages = 1_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Queue<PendingEditorMessage> _pending = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _snapshotRequests = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private NativeWebView? _webView;
    private PageContent? _currentPage;
    private MerdProject? _currentProject;
    private JsonObject? _themePayload;
    private Uri? _editorUri;
    private int _generation;
    private bool _ready;
    private bool _disposed;

    public bool IsAttached => _webView is not null;
    public event EventHandler? ContentChanged;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<MerdEditorPluginMessageEventArgs>? MessageReceived;

    public void Attach(NativeWebView webView, Uri editorUri)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(webView);
        ArgumentNullException.ThrowIfNull(editorUri);

        DetachWebView();
        _webView = webView;
        _editorUri = editorUri;
        _generation++;
        _ready = false;
        _webView.WebMessageReceived += OnWebMessageReceived;
        _webView.NavigationCompleted += OnNavigationCompleted;
        _webView.Source = editorUri;
    }

    public void ShowPage(PageContent page, MerdProject project)
    {
        _generation++;
        _currentPage = page;
        _currentProject = project;
        Send(new EditorEnvelope(EditorMessageTypes.LoadDocument, mapper.CreateLoadPayload(page, project)));
        if (_themePayload is not null)
        {
            Send(new EditorEnvelope(EditorMessageTypes.SetTheme, _themePayload.DeepClone()));
        }
    }

    public void Clear()
    {
        _generation++;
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
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(EditorProtocol.OperationTimeout);
            await SendCoreAsync(new EditorEnvelope(
                EditorMessageTypes.RequestSnapshot,
                new JsonObject { ["requestId"] = requestId }), cancellationToken: timeout.Token).ConfigureAwait(true);
            await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            RecoverFromTimeout();
            throw new TimeoutException("The editor did not respond in time.", exception);
        }
        finally
        {
            _snapshotRequests.TryRemove(requestId, out _);
        }
    }

    public void Focus() => Send(new EditorEnvelope(EditorMessageTypes.Focus));

    public void InsertContent(
        JsonObject node,
        JsonObject? assets = null,
        MerdEditorInsertionPlacement placement = MerdEditorInsertionPlacement.Selection)
    {
        ArgumentNullException.ThrowIfNull(node);
        Send(new EditorEnvelope(
            EditorMessageTypes.InsertContent,
            new JsonObject
            {
                ["node"] = node.DeepClone(),
                ["assets"] = assets?.DeepClone(),
                ["placement"] = placement == MerdEditorInsertionPlacement.TopLevelAfterSelection
                    ? "topLevelAfterSelection"
                    : "selection"
            }));
    }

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

    public void Send(string pluginId, string messageType, JsonNode? payload = null)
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

        _themePayload = payload.DeepClone().AsObject();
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
        if (body.Length > EditorProtocol.MaxMessageCharacters)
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
                    Forget(FlushPendingAsync(), "pending messages");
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

                default:
                    throw new InvalidDataException($"Unsupported editor message type '{envelope.Type}'.");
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

        MessageReceived?.Invoke(this, new MerdEditorPluginMessageEventArgs(
            pluginId,
            messageType,
            value["data"]?.DeepClone()));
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
        EnsureEnvelopeSize(envelope);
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
                _pending.Enqueue(new PendingEditorMessage(envelope, _generation));
            }
            return;
        }

        Forget(SendCoreAsync(envelope), envelope.Type);
    }

    private async Task SendCoreAsync(
        EditorEnvelope envelope,
        int? expectedGeneration = null,
        CancellationToken cancellationToken = default)
    {
        var generation = expectedGeneration ?? _generation;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(EditorProtocol.OperationTimeout);
        var lockTaken = false;
        try
        {
            await _sendLock.WaitAsync(timeout.Token).ConfigureAwait(true);
            lockTaken = true;
            if (_disposed || generation != _generation || !_ready || _webView is null)
            {
                return;
            }
            var json = JsonSerializer.Serialize(envelope, JsonOptions);
            if (json.Length > EditorProtocol.MaxMessageCharacters)
            {
                throw new InvalidDataException("The editor message exceeds the allowed size.");
            }
            var script = $"window.merdHost && window.merdHost.receive({json});";
            await _webView.InvokeScript(script).WaitAsync(timeout.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            RecoverFromTimeout();
            throw new TimeoutException("The editor did not respond in time.", exception);
        }
        finally
        {
            if (lockTaken) _sendLock.Release();
        }
    }

    private static void EnsureEnvelopeSize(EditorEnvelope envelope)
    {
        if (JsonSerializer.Serialize(envelope, JsonOptions).Length > EditorProtocol.MaxMessageCharacters)
        {
            throw new InvalidDataException("The editor message exceeds the allowed size.");
        }
    }

    private void RecoverFromTimeout()
    {
        _ready = false;
        _generation++;
        _pending.Clear();
        foreach (var completion in _snapshotRequests.Values)
        {
            completion.TrySetException(new TimeoutException("The editor did not respond in time."));
        }
        _snapshotRequests.Clear();

        if (_currentPage is not null && _currentProject is not null)
        {
            var load = new EditorEnvelope(
                EditorMessageTypes.LoadDocument,
                mapper.CreateLoadPayload(_currentPage, _currentProject));
            EnsureEnvelopeSize(load);
            _pending.Enqueue(new PendingEditorMessage(load, _generation));
            if (_themePayload is not null)
            {
                var theme = new EditorEnvelope(EditorMessageTypes.SetTheme, _themePayload.DeepClone());
                EnsureEnvelopeSize(theme);
                _pending.Enqueue(new PendingEditorMessage(theme, _generation));
            }
        }
        if (_webView is not null && _editorUri is not null)
        {
            _webView.Source = _editorUri;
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

    private async Task FlushPendingAsync()
    {
        while (_ready && _pending.TryDequeue(out var pending))
        {
            if (pending.Generation != _generation) continue;
            await SendCoreAsync(
                pending.Envelope,
                expectedGeneration: pending.Generation).ConfigureAwait(true);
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
        _editorUri = null;
        _themePayload = null;
    }

    private sealed record PendingEditorMessage(EditorEnvelope Envelope, int Generation);
}
