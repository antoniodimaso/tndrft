using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Application.Abstractions;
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
public sealed class NativeWebEditorGateway(IErrorHandler errors) : IPageEditorGateway, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Queue<EditorEnvelope> _pending = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _snapshotRequests = new();
    private NativeWebView? _webView;
    private PageContent? _currentPage;
    private MerdProject? _currentProject;
    private bool _ready;
    private bool _disposed;

    public bool IsAttached => _webView is not null;
    public event EventHandler? ContentChanged;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;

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
        Send(new EditorEnvelope(EditorMessageTypes.LoadDocument, TiptapDocumentMapper.CreateLoadPayload(page, project)));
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
        Send(new EditorEnvelope(EditorMessageTypes.InsertImage, TiptapDocumentMapper.CreateImagePayload(image, _currentProject)));
    }

    public void InsertMath(MathBlock math)
        => Send(new EditorEnvelope(EditorMessageTypes.InsertMath, new JsonObject { ["node"] = TiptapDocumentMapper.ToNode(math) }));

    public void InsertDrawing(DrawingBlock drawing)
        => Send(new EditorEnvelope(EditorMessageTypes.InsertDrawing, new JsonObject { ["node"] = TiptapDocumentMapper.ToNode(drawing) }));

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

                case EditorMessageTypes.Error:
                    var message = (envelope.Payload as JsonObject)?["message"]?.GetValue<string>() ?? "Unknown Tiptap error.";
                    var stack = (envelope.Payload as JsonObject)?["stack"]?.GetValue<string>();
                    errors.Report(
                        new InvalidOperationException(string.IsNullOrWhiteSpace(stack) ? message : $"{message}{Environment.NewLine}{stack}"),
                        "Tiptap editor");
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

        TiptapDocumentMapper.ApplyTiptapDocument(objectPayload["document"], _currentPage);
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
                _pending.Enqueue(envelope);
            }
            return;
        }

        Forget(SendCoreAsync(envelope), envelope.Type);
    }

    private async Task SendCoreAsync(EditorEnvelope envelope)
    {
        var json = JsonSerializer.Serialize(envelope, JsonOptions);
        var script = $"window.merdHost && window.merdHost.receive({json});";
        var webView = _webView;
        if (webView is not null)
        {
            await webView.InvokeScript(script);
        }
    }

    private async void Forget(Task task, string messageType)
    {
        try
        {
            await task;
        }
        catch (Exception exception)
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
