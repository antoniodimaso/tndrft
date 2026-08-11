
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Services;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Editor.Contracts;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Avalonia.Editor;

/// <summary>
/// Adapter between the platform-neutral editor gateway and Avalonia NativeWebView.
/// Tiptap only exchanges versioned JSON messages with this class.
/// </summary>
public sealed partial class NativeWebEditorGateway(IErrorHandler errors, TiptapDocumentMapper mapper) : IPageEditorGateway, IEditorTransport, IEditorTransferManager, IDisposable
{
    private const int TransferChunkCharacters = EditorProtocol.TransferChunkCharacters;
    private const int MaxTransferCharacters = EditorProtocol.MaxDocumentTransferCharacters;
    private const int MaxEditorAssetBytes = EditorProtocol.MaxAssetBytes;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly EditorPendingMessageQueue _pending = new(1_000);
    private readonly Queue<PendingInsertion> _deferredInsertions = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _snapshotRequests = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<EditorAcknowledgement>> _acknowledgements = new();
    private readonly EditorSnapshotTransferBuffer _snapshotTransfers = new(8, MaxTransferCharacters);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private CancellationTokenSource? _pageLoadCancellation;
    private NativeWebView? _webView;
    private PageContent? _currentPage;
    private MerdProject? _currentProject;
    private JsonObject? _themePayload;
    private Uri? _editorUri;
    private int _generation;
    private long _editorRevision;
    private bool _ready;
    private bool _trustedNavigation;
    private bool _disposed;

    public bool IsAttached => _webView is not null;
    public event EventHandler? ContentChanged;
    public event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<MerdEditorPluginMessageEventArgs>? MessageReceived;

    public void Attach(NativeWebView webView, Uri editorUri)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Attach(webView, editorUri));
            return;
        }
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(webView);
        ArgumentNullException.ThrowIfNull(editorUri);

        DetachWebView();
        _webView = webView;
        _editorUri = editorUri;
        _generation++;
        _ready = false;
        _trustedNavigation = false;
        _deferredInsertions.Clear();
        _snapshotTransfers.Clear();
        _webView.WebMessageReceived += OnWebMessageReceived;
        _webView.NavigationStarted += OnNavigationStarted;
        _webView.NavigationCompleted += OnNavigationCompleted;
        _webView.NewWindowRequested += OnNewWindowRequested;
        _webView.Source = editorUri;
    }

    public void ShowPage(PageContent page, MerdProject project)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowPage(page, project));
            return;
        }
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(project);
        _generation++;
        _deferredInsertions.Clear();
        _snapshotTransfers.Clear();
        var detached = ProjectSnapshot.Create(project);
        _currentPage = detached.Document.Traverse()
            .Select(node => node.Page)
            .FirstOrDefault(candidate => candidate?.Id == page.Id)
            ?? throw new InvalidOperationException("The selected page is not part of the supplied project.");
        _currentProject = detached;
        _editorRevision = 0;
        CancelPageLoad();
        if (_ready)
        {
            StartPageLoad(_currentPage, _currentProject, _generation);
        }
        if (_themePayload is not null)
        {
            Send(new EditorEnvelope(EditorMessageTypes.SetTheme, _themePayload.DeepClone()));
        }
    }

    public void Clear()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Clear);
            return;
        }
        _generation++;
        CancelPageLoad();
        _deferredInsertions.Clear();
        _snapshotTransfers.Clear();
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

    public void Focus()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Focus);
            return;
        }
        Send(new EditorEnvelope(EditorMessageTypes.Focus));
    }

    public void InsertContent(
        JsonObject node,
        JsonObject? assets = null,
        MerdEditorInsertionPlacement placement = MerdEditorInsertionPlacement.Selection)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!Dispatcher.UIThread.CheckAccess())

        {
            var nodeCopy = node.DeepClone().AsObject();
            var assetsCopy = assets?.DeepClone().AsObject();
            Dispatcher.UIThread.Post(() => InsertContent(nodeCopy, assetsCopy, placement));
            return;
        }
        var insertion = new PendingInsertion(
            node.DeepClone().AsObject(),
            assets?.DeepClone().AsObject(),
            placement,
            _generation);
        if (!_ready || _webView is null)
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

        Forget(SendInsertionAsync(insertion), EditorMessageTypes.InsertContent);
    }

    public void ExecuteCommand(string command, object? argument = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ExecuteCommand(command, argument));
            return;
        }
        if (TryExecuteNativeClipboardCommand(command))
        {
            return;
        }

        var payload = new EditorCommandPayload(
            command,
            argument is null ? null : JsonSerializer.SerializeToNode(argument, JsonOptions)).ToJson();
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
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SetZoom(zoomFactor));
            return;
        }
        Send(new EditorEnvelope(EditorMessageTypes.SetZoom, new JsonObject { ["zoomFactor"] = zoomFactor }));
    }

    /// <summary>
    /// Sends a top-level block replacement/removal without replacing the
    /// complete page snapshot. Snapshot loading remains the compatibility
    /// fallback for initial load and recovery.
    /// </summary>
    public bool TryApplyIncrementalUpdate(DocumentBlock block, long revision)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => TryApplyIncrementalUpdate(block, revision));
            return true;
        }
        if (_currentPage is null || !_ready || _webView is null || revision <= _editorRevision)
        {
            return false;
        }

        var payload = new EditorIncrementalUpdatePayload(
            _currentPage.Id,
            revision,
            block.Id,
            mapper.ToNode(block));
        _editorRevision = revision;
        Send(new EditorEnvelope(EditorMessageTypes.ApplyIncrementalUpdate, payload.ToJson()));
        return true;
    }

    public async ValueTask<EditorAcknowledgement> SendAsync(
        EditorEnvelope message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var messageId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<EditorAcknowledgement>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_acknowledgements.TryAdd(messageId, completion))
        {
            throw new InvalidOperationException("The editor message identifier was already in use.");
        }
        try
        {
            await SendCoreAsync(
                message with { MessageId = messageId },
                _generation,
                cancellationToken).ConfigureAwait(true);
            return await completion.Task.WaitAsync(EditorProtocol.OperationTimeout, cancellationToken)
                .ConfigureAwait(true);
        }
        finally
        {
            _acknowledgements.TryRemove(messageId, out _);
        }
    }

    public async Task TransferAssetAsync(
        Guid assetId,
        IAssetContent content,
        string mediaType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        if (assetId == Guid.Empty) throw new ArgumentException("The asset identifier is invalid.", nameof(assetId));
        if (content.Length > MaxEditorAssetBytes)
        {
            throw new InvalidDataException("The editor asset exceeds the transfer limit.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _pageLoadCancellation?.Token ?? CancellationToken.None);
        var token = linked.Token;
        var generation = _generation;
        var transferId = Guid.NewGuid().ToString("N");
        await BeginAssetTransferAsync(
            transferId,
            assetId.ToString("D"),
            $"data:{mediaType};base64",
            generation,
            token).ConfigureAwait(true);

        await using var stream = await content.OpenReadAsync(token).ConfigureAwait(true);
        var buffer = new byte[192 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(true);
            if (read == 0) break;
            await AppendAssetChunkAsync(
                transferId,
                Convert.ToBase64String(buffer, 0, read),
                generation,
                token).ConfigureAwait(true);
        }
        await CommitAssetTransferAsync(transferId, generation, token).ConfigureAwait(true);
    }

    public void Send(string pluginId, string messageType, JsonNode? payload = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var payloadCopy = payload?.DeepClone();
            Dispatcher.UIThread.Post(() => Send(pluginId, messageType, payloadCopy));
            return;
        }
        Send(new EditorEnvelope(EditorMessageTypes.PluginMessage, new JsonObject

        {
            ["pluginId"] = pluginId,
            ["messageType"] = messageType,
            ["data"] = payload?.DeepClone()
        }));
    }

    public void SetTheme(IReadOnlyDictionary<string, string> colors)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var copy = new Dictionary<string, string>(colors, StringComparer.Ordinal);
            Dispatcher.UIThread.Post(() => SetTheme(copy));
            return;
        }
        var payload = new JsonObject();
        foreach (var (key, value) in colors)
        {
            payload[key] = value;
        }

        _themePayload = payload.DeepClone().AsObject();
        Send(new EditorEnvelope(EditorMessageTypes.SetTheme, payload));
    }

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        _ready = false;
        _trustedNavigation = false;
        if (e.Request is null || !IsEditorUri(e.Request))
        {
            e.Cancel = true;
            errors.Report(
                new InvalidOperationException("The embedded editor blocked navigation outside its packaged page."),
                "validate editor navigation",
                notifyUser: false);
            return;
        }
        _trustedNavigation = true;
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            errors.Report(new InvalidOperationException("The embedded Tiptap editor could not be loaded."), "load editor");
            return;
        }
        _trustedNavigation = _webView?.Source is { } source && IsEditorUri(source);
    }

    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        errors.Report(
            new InvalidOperationException("The embedded editor blocked a new-window request."),
            "validate editor navigation",
            notifyUser: false);
    }

    private bool IsEditorUri(Uri candidate)
        => _editorUri is not null
            && Uri.Compare(
                candidate,
                _editorUri,
                UriComponents.AbsoluteUri,
                UriFormat.SafeUnescaped,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0;

    private void CancelPageLoad()
    {
        _pageLoadCancellation?.Cancel();
        _pageLoadCancellation?.Dispose();
        _pageLoadCancellation = null;
    }

    private void Send(EditorEnvelope envelope)
    {
        if (_disposed) return;
        EnsureEnvelopeSize(envelope);
        if (!_ready || _webView is null)
        {
            if (envelope.Type is not EditorMessageTypes.Focus)
            {
                try
                {
                    _pending.Enqueue(envelope, _generation);
                }
                catch (InvalidOperationException exception)
                {
                    errors.Report(exception, $"queue editor message '{envelope.Type}'");
                    throw;
                }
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
        var nextGeneration = _generation + 1;
        var rejectedCount = _pending.PrepareForRecovery(nextGeneration);
        var deferred = _deferredInsertions
            .Select(item => item with { Generation = nextGeneration })
            .ToArray();
        _ready = false;
        _trustedNavigation = false;
        _generation = nextGeneration;
        CancelPageLoad();
        _deferredInsertions.Clear();
        foreach (var item in deferred) _deferredInsertions.Enqueue(item);
        if (rejectedCount != 0)
        {
            errors.Report(
                new InvalidOperationException(
                    $"{rejectedCount} editor operation(s) could not be replayed after recovery."),
                "recover editor operations");
        }
        foreach (var completion in _snapshotRequests.Values)
        {
            completion.TrySetException(new TimeoutException("The editor did not respond in time."));
        }
        _snapshotRequests.Clear();
        _snapshotTransfers.Clear();

        if (_themePayload is not null)
        {
            var theme = new EditorEnvelope(EditorMessageTypes.SetTheme, _themePayload.DeepClone());
            EnsureEnvelopeSize(theme);
            if (!_pending.Contains(EditorMessageTypes.SetTheme))
            {
                _pending.Enqueue(theme, _generation);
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
        catch (OperationCanceledException)
        {
            // Superseded page transfers are expected during navigation and shutdown.
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            var notifyUser = messageType is EditorMessageTypes.InsertContent
                or EditorMessageTypes.ExecuteCommand
                or EditorMessageTypes.PluginMessage;
            errors.Report(exception, $"send '{messageType}' to editor", notifyUser);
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
        _webView.NavigationStarted -= OnNavigationStarted;
        _webView.NavigationCompleted -= OnNavigationCompleted;
        _webView.NewWindowRequested -= OnNewWindowRequested;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPageLoad();
        DetachWebView();
        _pending.Clear();
        _deferredInsertions.Clear();
        foreach (var completion in _snapshotRequests.Values)
        {

            completion.TrySetCanceled();
        }
        _snapshotRequests.Clear();
        foreach (var completion in _acknowledgements.Values)
        {
            completion.TrySetCanceled();
        }
        _acknowledgements.Clear();
        _snapshotTransfers.Clear();
        _webView = null;
        _editorUri = null;
        _themePayload = null;
    }

    private sealed record PendingInsertion(
        JsonObject Node,
        JsonObject? Assets,
        MerdEditorInsertionPlacement Placement,
        int Generation);
}

