
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Avalonia.Services;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Validation;
using tndrft.Editor.Contracts;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;

namespace tndrft.Avalonia.Editor;





public sealed class NativeWebEditorGateway : IPageEditorGateway, IEditorTransport, IEditorTransferManager, IDisposable
{
    private const int MaxTransferCharacters = EditorProtocol.MaxDocumentTransferCharacters;

    private readonly EditorPendingMessageQueue _pending = new(1_000);
    private readonly EditorOperationRegistry _operations = new();
    private readonly EditorPageSession _pageSession = new();
    private readonly EditorSnapshotTransferBuffer _snapshotTransfers = new(8, MaxTransferCharacters);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly TiptapDocumentMapper _mapper;
    private readonly EditorWebViewLifecycle _webViewLifecycle;
    private long _editorRevision;
    private EditorSynchronizationState _synchronizationState = EditorSynchronizationState.Unknown;
    private bool _disposed;
    private readonly EditorUiTaskRunner _tasks;
    private readonly EditorRecoveryCoordinator _recovery;
    private readonly EditorMessageTransport _transport;
    private readonly EditorCommandCoordinator _commands;
    private readonly EditorTransferCoordinator _transfer;
    private readonly EditorMessageRouter _messageRouter;

    public NativeWebEditorGateway(IErrorHandler errors, TiptapDocumentMapper mapper)
    {
        _mapper = mapper;
        _webViewLifecycle = new EditorWebViewLifecycle(errors);
        _tasks = new EditorUiTaskRunner((exception, operation, notifyUser) =>
            errors.Report(exception, operation, notifyUser));
        EditorCommandCoordinator? commands = null;
        EditorTransferCoordinator? transfer = null;
        transfer = new EditorTransferCoordinator(
            _pageSession,
            _webViewLifecycle,
            mapper,
            SendCoreAsync,
            Track,
            FlushPendingAsync,
            () => commands?.TryDequeueDeferred(out var insertion) == true ? insertion : null,
            () => _currentPage,
            () => _currentSnapshot,
            generation =>
            {
                if (generation == _generation)
                {
                    _synchronizationState = EditorSynchronizationState.Clean;
                }
            });
        commands = new EditorCommandCoordinator(
            errors,
            _webViewLifecycle,
            Send,
            Track,
            insertion => transfer is null
                ? Task.FromException(new InvalidOperationException("The editor transfer coordinator is not initialized."))
                : transfer.SendInsertionAsync(insertion));
        _commands = commands;
        _transfer = transfer;
        _recovery = new EditorRecoveryCoordinator(
            errors,
            _pending,
            _operations,
            _pageSession,
            _webViewLifecycle,
            _snapshotTransfers,
            _commands.CaptureDeferredInsertions,
            _commands.RestoreDeferredInsertions,
            () => _commands.ThemePayload is { } theme
                ? new EditorEnvelope(EditorMessageTypes.SetTheme, theme)
                : null);
        _transport = new EditorMessageTransport(
            errors,
            _pending,
            _pageSession,
            _webViewLifecycle,
            _tasks,
            _sendLock,
            _recovery,
            () => _disposed);
        _messageRouter = new EditorMessageRouter(
            errors,
            _webViewLifecycle,
            _pageSession,
            mapper,
            _operations,
            _snapshotTransfers,
            () => _transfer.InitializeReadyEditorAsync(),
            Track);
        _messageRouter.ContentChanged += (_, args) =>
        {
            _synchronizationState = EditorSynchronizationState.Pending;
            ContentChanged?.Invoke(this, args);
        };
        _messageRouter.SnapshotCommitted += (_, args) => SnapshotCommitted?.Invoke(this, args);
        _messageRouter.StatusChanged += (_, args) => StatusChanged?.Invoke(this, args);
        _messageRouter.MessageReceived += (_, args) => MessageReceived?.Invoke(this, args);
        _webViewLifecycle.WebMessageReceived += _messageRouter.OnWebMessageReceived;
    }

    private PageContent? _currentPage { get => _pageSession.Page; set => _pageSession.Page = value; }
    private DocumentSnapshot? _currentSnapshot { get => _pageSession.Snapshot; set => _pageSession.Snapshot = value; }
    private int _generation { get => _pageSession.Generation; set => _pageSession.Generation = value; }
    private NativeWebView? _webView => _webViewLifecycle.WebView;

    public bool IsAttached => _webView is not null;
    internal JsonObject? ThemePayload => _commands.ThemePayload;
    public event EventHandler? ContentChanged;
    public event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<EditorPluginMessageEventArgs>? MessageReceived;
    public EditorSynchronizationState SynchronizationState => _synchronizationState;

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

        _webViewLifecycle.Attach(webView, editorUri);
        _transfer.InvalidateRuntimeCaches();
        _generation++;
        _pageSession.IsDocumentReady = false;
        _synchronizationState = EditorSynchronizationState.Unknown;
        _commands.Clear();
        _snapshotTransfers.Clear();
    }

    public void ShowPage(PageContent page, DocumentSnapshot snapshot)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowPage(page, snapshot));
            return;
        }
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(snapshot);
        _generation++;
        _pageSession.IsDocumentReady = false;
        _synchronizationState = EditorSynchronizationState.Unknown;
        _commands.Clear();
        _snapshotTransfers.Clear();
        if (!snapshot.Document.Traverse().Any(node => node.Page?.Id == page.Id))
            throw new InvalidOperationException("The selected page is not part of the supplied project.");
        _currentPage = page;
        _currentSnapshot = snapshot;
        _editorRevision = 0;
        _pageSession.CancelTransfer();
        if (_webViewLifecycle.IsReady)
        {
            _transfer.StartPageLoad(_currentPage, _currentSnapshot, _generation);
        }
        if (_commands.ThemePayload is { } theme)
        {
            Send(new EditorEnvelope(EditorMessageTypes.SetTheme, theme));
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
        _pageSession.IsDocumentReady = false;
        _synchronizationState = EditorSynchronizationState.Unknown;
        _pageSession.CancelTransfer();
        _commands.Clear();
        _snapshotTransfers.Clear();
        _currentPage = null;
        _currentSnapshot = null;
        _transfer.InvalidateRuntimeCaches();
        Send(new EditorEnvelope(EditorMessageTypes.Clear));
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        if (_synchronizationState != EditorSynchronizationState.Pending)
        {
            return;
        }
        if (_disposed || !_webViewLifecycle.IsReady || _webView is null || _currentPage is null)
        {
            return;
        }

        var (requestId, completion) = _operations.BeginSnapshot();

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(EditorProtocol.OperationTimeout);
            await SendCoreAsync(new EditorEnvelope(
                EditorMessageTypes.RequestSnapshot,
                new JsonObject { ["requestId"] = requestId }), cancellationToken: timeout.Token).ConfigureAwait(true);
            await completion.WaitAsync(timeout.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            _recovery.RecoverFromTimeout();
            throw new TimeoutException("The editor did not respond in time.", exception);
        }
        finally
        {
            _operations.RemoveSnapshot(requestId);
        }
    }

    public void CompleteSnapshotPersistence(Guid pageContentId, bool succeeded)
    {
        if (_currentPage?.Id != pageContentId) return;
        _synchronizationState = succeeded
            ? EditorSynchronizationState.Clean
            : EditorSynchronizationState.Pending;
    }

    public void Focus()
        => _commands.Focus();

    public void InsertContent(
        JsonObject node,
        JsonObject? assets = null,
        EditorInsertionPlacement placement = EditorInsertionPlacement.Selection)
        => _commands.InsertContent(node, assets, placement, _generation);

    public void ExecuteCommand(EditorCommand command)
        => _commands.ExecuteCommand(command);

    public void ExecutePluginCommand(string command, object? argument)
        => _commands.ExecutePluginCommand(command, argument);

    public void SetZoom(double zoomFactor)
        => _commands.SetZoom(zoomFactor);






    public bool TryApplyIncrementalUpdate(DocumentBlock block, long revision)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => TryApplyIncrementalUpdate(block, revision));
            return true;
        }
        if (_currentPage is null || !_webViewLifecycle.IsReady || _webView is null || revision <= _editorRevision)
        {
            return false;
        }

        var payload = new EditorIncrementalUpdatePayload(
            _currentPage.Id,
            revision,
            block.Id,
            _mapper.ToNode(block));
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
        var completion = _operations.BeginAcknowledgement(messageId);
        try
        {
            await SendCoreAsync(
                message with { MessageId = messageId },
                _generation,
                cancellationToken).ConfigureAwait(true);
            return await completion.WaitAsync(EditorProtocol.OperationTimeout, cancellationToken)
                .ConfigureAwait(true);
        }
        finally
        {
            _operations.RemoveAcknowledgement(messageId);
        }
    }

    public async Task TransferAssetAsync(
        Guid assetId,
        IAssetContent content,
        string mediaType,
        CancellationToken cancellationToken = default)
        => await _transfer.TransferAssetAsync(assetId, content, mediaType, cancellationToken).ConfigureAwait(true);

    public void Send(string pluginId, string messageType, JsonNode? payload = null, int contractVersion = 1)
    {
        _ = PluginId.Parse(pluginId);
        _ = PluginMessageId.Parse(messageType);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(contractVersion);
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var payloadCopy = payload?.DeepClone();
            Dispatcher.UIThread.Post(() => Send(pluginId, messageType, payloadCopy, contractVersion));
            return;
        }
        Send(new EditorEnvelope(EditorMessageTypes.PluginMessage, new JsonObject

        {
            ["pluginId"] = pluginId,
            ["messageType"] = messageType,
            ["contractVersion"] = contractVersion,
            ["messageId"] = Guid.NewGuid().ToString("N"),
            ["pageId"] = _currentPage?.Id.ToString("D"),
            ["generation"] = _generation,
            ["data"] = payload?.DeepClone()
        }));
    }

    public void SetTheme(
        IReadOnlyDictionary<string, string> colors,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> pluginColors)
        => _commands.SetTheme(colors, pluginColors);

    private void Send(EditorEnvelope envelope)
        => _transport.Send(envelope);

    private Task SendCoreAsync(
        EditorEnvelope envelope,
        int? expectedGeneration = null,
        CancellationToken cancellationToken = default)
        => _transport.SendCoreAsync(envelope, expectedGeneration, cancellationToken);

    private void Track(Task task, string messageType)
        => _transport.Track(task, messageType);

    private async Task FlushPendingAsync()
        => await _transport.FlushPendingAsync().ConfigureAwait(true);

    private void DetachWebView()
    {
        _webViewLifecycle.WebMessageReceived -= _messageRouter.OnWebMessageReceived;
        _webViewLifecycle.Detach();
        _synchronizationState = EditorSynchronizationState.Unknown;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pageSession.CancelTransfer();
        DetachWebView();
        _transport.Clear();
        _commands.Clear();
        _operations.CancelAll();
        _tasks.Dispose();
        _pageSession.Dispose();
        _snapshotTransfers.Clear();
        _webViewLifecycle.Dispose();
    }

}
