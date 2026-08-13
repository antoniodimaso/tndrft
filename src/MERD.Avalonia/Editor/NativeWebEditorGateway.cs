
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Results;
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
public sealed partial class NativeWebEditorGateway : IPageEditorGateway, IEditorTransport, IEditorTransferManager, IDisposable
{
    private const int TransferChunkCharacters = EditorProtocol.TransferChunkCharacters;
    private const int MaxTransferCharacters = EditorProtocol.MaxDocumentTransferCharacters;
    private const int MaxEditorAssetBytes = EditorProtocol.MaxAssetBytes;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly EditorPendingMessageQueue _pending = new(1_000);
    private readonly Queue<EditorPendingInsertion> _deferredInsertions = new();
    private readonly EditorOperationRegistry _operations = new();
    private readonly EditorPageSession _pageSession = new();
    private readonly EditorSnapshotTransferBuffer _snapshotTransfers = new(8, MaxTransferCharacters);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly IErrorHandler _errors;
    private readonly TiptapDocumentMapper _mapper;
    private readonly EditorWebViewLifecycle _webViewLifecycle;
    private JsonObject? _themePayload;
    private long _editorRevision;
    private bool _disposed;
    private readonly EditorUiTaskRunner _tasks;
    private readonly EditorRecoveryCoordinator _recovery;
    private readonly EditorMessageTransport _transport;

    public NativeWebEditorGateway(IErrorHandler errors, TiptapDocumentMapper mapper)
    {
        _errors = errors;
        _mapper = mapper;
        _webViewLifecycle = new EditorWebViewLifecycle(errors);
        _tasks = new EditorUiTaskRunner((exception, operation, notifyUser) =>
            errors.Report(exception, operation, notifyUser));
        _recovery = new EditorRecoveryCoordinator(
            errors,
            _pending,
            _operations,
            _pageSession,
            _webViewLifecycle,
            _snapshotTransfers,
            () => _deferredInsertions.ToArray(),
            insertions =>
            {
                _deferredInsertions.Clear();
                foreach (var insertion in insertions) _deferredInsertions.Enqueue(insertion);
            },
            () => _themePayload is null
                ? null
                : new EditorEnvelope(EditorMessageTypes.SetTheme, _themePayload.DeepClone()));
        _transport = new EditorMessageTransport(
            errors,
            _pending,
            _pageSession,
            _webViewLifecycle,
            _tasks,
            _sendLock,
            _recovery,
            () => _disposed);
        _webViewLifecycle.WebMessageReceived += OnWebMessageReceived;
    }

    private CancellationTokenSource? _pageLoadCancellation
    {
        get => _pageSession.TransferCancellation;
        set => _pageSession.TransferCancellation = value;
    }
    private PageContent? _currentPage { get => _pageSession.Page; set => _pageSession.Page = value; }
    private DocumentSnapshot? _currentSnapshot { get => _pageSession.Snapshot; set => _pageSession.Snapshot = value; }
    private int _generation { get => _pageSession.Generation; set => _pageSession.Generation = value; }
    private NativeWebView? _webView => _webViewLifecycle.WebView;
    private Uri? _editorUri => _webViewLifecycle.EditorUri;
    private bool _ready { get => _webViewLifecycle.IsReady; set => _webViewLifecycle.SetReady(value); }
    private bool _trustedNavigation
    {
        get => _webViewLifecycle.IsTrustedNavigation;
        set
        {
            if (value) _webViewLifecycle.SetTrustedNavigation();
            else _webViewLifecycle.ResetTrust();
        }
    }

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

        _webViewLifecycle.Attach(webView, editorUri);
        _generation++;
        _ready = false;
        _trustedNavigation = false;
        _deferredInsertions.Clear();
        _snapshotTransfers.Clear();
        _webViewLifecycle.WebMessageReceived -= OnWebMessageReceived;
        _webViewLifecycle.WebMessageReceived += OnWebMessageReceived;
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
        _deferredInsertions.Clear();
        _snapshotTransfers.Clear();
        _currentPage = snapshot.Document.Traverse()
            .Select(node => node.Page)
            .FirstOrDefault(candidate => candidate?.Id == page.Id)
            ?? throw new InvalidOperationException("The selected page is not part of the supplied project.");
        _currentSnapshot = snapshot;
        _editorRevision = 0;
        CancelPageLoad();
        if (_ready)
        {
            StartPageLoad(_currentPage, _currentSnapshot, _generation);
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
        _currentSnapshot = null;
        Send(new EditorEnvelope(EditorMessageTypes.Clear));
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !_ready || _webView is null || _currentPage is null)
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
        var insertion = new EditorPendingInsertion(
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
                _errors.Report(exception, "queue editor insertion");
                throw exception;
            }
            _deferredInsertions.Enqueue(insertion);
            return;
        }

        Track(SendInsertionAsync(insertion), EditorMessageTypes.InsertContent);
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

    private void CancelPageLoad()
        => _pageSession.CancelTransfer();

    private void Send(EditorEnvelope envelope)
        => _transport.Send(envelope);

    private Task SendCoreAsync(
        EditorEnvelope envelope,
        int? expectedGeneration = null,
        CancellationToken cancellationToken = default)
        => _transport.SendCoreAsync(envelope, expectedGeneration, cancellationToken);

    private static void EnsureEnvelopeSize(EditorEnvelope envelope)
        => EditorMessageTransport.EnsureEnvelopeSize(envelope);

    private void RecoverFromTimeout()
        => _recovery.RecoverFromTimeout();

    private void Track(Task task, string messageType)
        => _transport.Track(task, messageType);

    private async Task FlushPendingAsync()
        => await _transport.FlushPendingAsync().ConfigureAwait(true);

    private void DetachWebView()
    {
        _webViewLifecycle.WebMessageReceived -= OnWebMessageReceived;
        _webViewLifecycle.Detach();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPageLoad();
        DetachWebView();
        _transport.Clear();
        _deferredInsertions.Clear();
        _operations.CancelAll();
        _tasks.Dispose();
        _pageSession.Dispose();
        _snapshotTransfers.Clear();
        _webViewLifecycle.Dispose();
        _themePayload = null;
    }

}
