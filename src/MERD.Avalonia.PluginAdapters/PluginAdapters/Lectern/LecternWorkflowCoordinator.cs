using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Domain.Assets;
using MERD.Domain.Validation;
using MERD.Extensibility.Contracts;

namespace MERD.Avalonia.PluginAdapters.Lectern;

/// <summary>
/// Coordinates Lectern's document workflow, WebView messages, and PDF loads.
/// The view forwards lifecycle events here and retains only Avalonia wiring.
/// </summary>
internal sealed class LecternWorkflowCoordinator : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int ViewerReadyAttempts = 120;
    private static readonly TimeSpan ViewerReadyRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ViewerLoadTimeout = TimeSpan.FromSeconds(60);

    private readonly LecternDocumentController _document;
    private readonly IFileDialogService _files;
    private readonly IErrorHandler _errors;
    private readonly UiTaskRunner _tasks;
    private readonly LecternWebViewLifecycleCoordinator _webViewLifecycle;
    private readonly LecternAssetStreamCoordinator _assetStream;
    private readonly LecternPresentationCoordinator _presentation;
    private CancellationTokenSource? _loadCancellation;
    private TaskCompletionSource<bool>? _stateSnapshotCompletion;
    private TaskCompletionSource<bool>? _viewerLoadCompletion;
    private IReadOnlyDictionary<string, string>? _pendingTheme;
    private Guid? _loadedAssetId;
    private string? _activeLoadId;
    private string? _viewerStartupError;
    private bool _ready;
    private int _loadsWaitingForReady;
    private bool _disposed;
    private int _pageCount;

    public LecternWorkflowCoordinator(
        LecternDocumentController document,
        IFileDialogService files,
        IErrorHandler errors,
        UiTaskRunner tasks,
        LecternWebViewLifecycleCoordinator webViewLifecycle,
        LecternAssetStreamCoordinator assetStream,
        LecternPresentationCoordinator presentation)
    {
        _document = document;
        _files = files;
        _errors = errors;
        _tasks = tasks;
        _webViewLifecycle = webViewLifecycle;
        _assetStream = assetStream;
        _presentation = presentation;
    }

    public bool IsReady => _ready;
    public Guid? LoadedAssetId => _loadedAssetId;

    public void OnPanelHiding()
    {
        if (_ready && _loadedAssetId is not null)
        {
            _tasks.Run(InvokeScriptAsync("window.lecternHost && window.lecternHost.requestState();"), "save Lectern position");
        }
    }

    public void OnPanelShown()
    {
        _webViewLifecycle.EnsureViewerStarted();
        if (!_ready)
        {
            _tasks.Run(RequestLecternReadyAsync(), "initialize Lectern bridge");
        }
    }

    public void SetTheme(IReadOnlyDictionary<string, string> colors)
    {
        _pendingTheme = new Dictionary<string, string>(colors, StringComparer.Ordinal);
        if (_ready)
        {
            _tasks.Run(SendThemeAsync(_pendingTheme), "apply Lectern theme");
        }
    }

    public async Task FlushStateAsync(CancellationToken cancellationToken = default)
    {
        if (!_ready || _loadedAssetId is null)
        {
            return;
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _stateSnapshotCompletion = completion;
        try
        {
            await InvokeScriptAsync("window.lecternHost && window.lecternHost.requestState();", cancellationToken);
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);
        }
        catch (TimeoutException)
        {
            // The continuously debounced state is already a safe fallback.
        }
        finally
        {
            if (ReferenceEquals(_stateSnapshotCompletion, completion))
            {
                _stateSnapshotCompletion = null;
            }
        }
    }

    public Task RunOpenPdfAsync()
        => _errors.RunAsync("open a PDF in Lectern", OpenPdfAsync);

    public void OnDocumentChanged(object? sender, LecternViewState state)
    {
        void Sync()
        {
            _loadedAssetId = null;
            _pageCount = 0;
            _presentation.UpdateChrome(state, _pageCount);
            if (_ready)
            {
                _tasks.Run(LoadPdfAsync(state), "restore Lectern PDF");
            }
        }

        if (Dispatcher.UIThread.CheckAccess()) Sync();
        else Dispatcher.UIThread.Post(Sync);
    }

    public void OnNavigationReady(object? sender, EventArgs e)
        => _tasks.Run(RequestLecternReadyAsync(), "initialize Lectern bridge");

    public void OnNavigationReplaced(object? sender, EventArgs e)
    {
        _ready = false;
        _viewerStartupError = null;
        _viewerLoadCompletion?.TrySetCanceled();
        _loadCancellation?.Cancel();
    }

    public void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (!_webViewLifecycle.IsTrustedNavigation)
        {
            _errors.Report(
                new InvalidDataException("A message from an untrusted Lectern navigation was rejected."),
                "process Lectern message",
                notifyUser: false);
            return;
        }
        if (string.IsNullOrWhiteSpace(e.Body) || e.Body.Length > 1024 * 1024)
        {
            _errors.Report(
                new InvalidDataException("Lectern sent an empty or oversized message."),
                "process Lectern message",
                notifyUser: false);
            return;
        }
        if (Dispatcher.UIThread.CheckAccess()) ProcessMessage(e.Body);
        else Dispatcher.UIThread.Post(() => ProcessMessage(e.Body));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _viewerLoadCompletion?.TrySetCanceled();
        _tasks.Dispose();
        _document.Dispose();
        _webViewLifecycle.Dispose();
    }

    private Task RequestLecternReadyAsync()
        => InvokeScriptAsync(
            """
            (() => {
              if (window.lecternHost && typeof window.lecternHost.announceReady === 'function') {
                window.lecternHost.announceReady();
                return;
              }
              if (window.__lecternFatalMessage && typeof window.invokeCSharpAction === 'function') {
                window.invokeCSharpAction(JSON.stringify({
                  type: 'boot-error',
                  message: String(window.__lecternFatalMessage)
                }));
              }
            })();
            """);

    private async Task EnsureLecternReadyAsync(CancellationToken cancellationToken)
    {
        _webViewLifecycle.EnsureViewerStarted();
        Interlocked.Increment(ref _loadsWaitingForReady);
        try
        {
            for (var attempt = 0; attempt < ViewerReadyAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_ready)
                {
                    return;
                }
                if (!string.IsNullOrWhiteSpace(_viewerStartupError))
                {
                    throw new InvalidOperationException(_viewerStartupError);
                }

                if (attempt % 10 == 0)
                {
                    try
                    {
                        await RequestLecternReadyAsync();
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException
                        and not StackOverflowException and not AccessViolationException)
                    {
                        // Navigation or bridge injection may still be completing. Retry below.
                    }
                }
                await Task.Delay(ViewerReadyRetryDelay, cancellationToken);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _loadsWaitingForReady);
        }

        throw new InvalidOperationException(
            "Lectern did not initialize its PDF viewer. The viewer startup error was written to the MERD diagnostic log.");
    }

    private void MarkLecternReady()
    {
        if (_disposed)
        {
            return;
        }

        var firstReady = !_ready;
        _ready = true;
        _viewerStartupError = null;
        if (_pendingTheme is not null)
        {
            _tasks.Run(SendThemeAsync(_pendingTheme), "apply Lectern theme");
        }
        if (firstReady && Volatile.Read(ref _loadsWaitingForReady) == 0)
        {
            _tasks.Run(LoadPdfAsync(_document.State), "restore Lectern PDF");
        }
    }

    private void ProcessMessage(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Lectern sent a non-object message.");
            }
            var type = root.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            switch (type)
            {
                case "ready":
                    MarkLecternReady();
                    break;
                case "loading":
                    _presentation.SetLoadingStatus();
                    break;
                case "state":
                    ApplyViewerState(root);
                    break;
                case "loaded":
                    ApplyViewerState(root);
                    CompleteViewerLoad(root, null);
                    break;
                case "boot-error":
                    {
                        var message = ReadMessage(root, "Lectern could not initialize its PDF viewer.");
                        _viewerStartupError = message;
                        var exception = new InvalidOperationException(message);
                        if (!CompleteViewerLoad(root, exception)) _errors.Report(exception, "initialize Lectern");
                        break;
                    }
                case "error":
                    {
                        _loadedAssetId = null;
                        _pageCount = 0;
                        _presentation.SetPdfErrorStatus();
                        var message = ReadMessage(root, "PDF.js could not open the selected document.");
                        var exception = new InvalidOperationException(message);
                        if (!CompleteViewerLoad(root, exception)) _errors.Report(exception, "render a PDF in Lectern");
                        break;
                    }
                default:
                    throw new InvalidDataException($"Lectern sent an unsupported message type '{type ?? "<missing>"}'.");
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            _errors.Report(exception, "process Lectern message", notifyUser: false);
        }
    }

    private static string ReadMessage(JsonElement root, string fallback)
        => root.TryGetProperty("message", out var messageElement)
            ? messageElement.GetString() ?? fallback
            : fallback;

    private bool CompleteViewerLoad(JsonElement root, Exception? exception)
    {
        var loadId = root.TryGetProperty("loadId", out var loadIdElement) ? loadIdElement.GetString() : null;
        if (_viewerLoadCompletion is null || _activeLoadId is null) return false;
        if (!string.IsNullOrWhiteSpace(loadId) && !string.Equals(loadId, _activeLoadId, StringComparison.Ordinal)) return true;
        if (exception is null) _viewerLoadCompletion.TrySetResult(true);
        else _viewerLoadCompletion.TrySetException(exception);
        return true;
    }

    private void ApplyViewerState(JsonElement root)
    {
        if (root.TryGetProperty("pageCount", out var pageCountElement) && pageCountElement.TryGetInt32(out var pageCount))
            _pageCount = Math.Max(0, pageCount);

        var state = _document.State;
        var changed = false;
        if (root.TryGetProperty("pageNumber", out var pageElement) && pageElement.TryGetInt32(out var pageNumber))
        {
            pageNumber = Math.Max(1, pageNumber);
            if (state.PageNumber != pageNumber) { state.PageNumber = pageNumber; changed = true; }
        }
        if (root.TryGetProperty("pageOffsetRatio", out var offsetElement) && offsetElement.TryGetDouble(out var offset))
        {
            offset = Math.Clamp(offset, 0, 1);
            if (Math.Abs(state.PageOffsetRatio - offset) > 0.002) { state.PageOffsetRatio = offset; changed = true; }
        }
        if (root.TryGetProperty("zoomPercent", out var zoomElement) && zoomElement.TryGetDouble(out var zoom))
        {
            zoom = LecternPresentationCoordinator.ClosestZoom(zoom);
            if (Math.Abs(state.ZoomPercent - zoom) > 0.1) { state.ZoomPercent = zoom; changed = true; }
            _presentation.SetZoomSelection(zoom);
        }

        _presentation.UpdatePageStatus(state.PageNumber, _pageCount);
        if (changed) _document.PersistState();
        _stateSnapshotCompletion?.TrySetResult(true);
    }

    private async Task OpenPdfAsync()
    {
        var path = await _files.OpenPdfAsync();
        if (string.IsNullOrWhiteSpace(path)) return;

        var state = _document.State;
        var selection = await _document.PreparePdfAsync(path);
        try
        {
            await LoadPdfAsync(selection.Candidate, selection.Asset);
        }
        catch
        {
            _presentation.UpdateChrome(state, _pageCount);
            throw;
        }

        _document.Commit(selection);
        _presentation.UpdateChrome(_document.State, _pageCount);
    }

    private async Task LoadPdfAsync(LecternViewState state, ProjectAsset? preparedAsset = null)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = new CancellationTokenSource();
        var cancellationToken = _loadCancellation.Token;

        await EnsureLecternReadyAsync(cancellationToken);
        var asset = preparedAsset ?? (state.PdfAssetId is { } assetId ? _document.FindAsset(assetId) : null);
        if (asset is null)
        {
            _loadedAssetId = null;
            _pageCount = 0;
            _presentation.UpdateChrome(state, _pageCount);
            await InvokeScriptAsync("window.lecternHost && window.lecternHost.clear();", cancellationToken);
            return;
        }
        if (asset.Length <= 0 || asset.Length > DomainRules.MaxAssetBytes)
            throw new InvalidDataException("Lectern supports PDF files between 1 byte and 100 MiB.");

        state.PdfAssetId = asset.Id;
        state.PdfFileName = string.IsNullOrWhiteSpace(state.PdfFileName) ? asset.FileName : state.PdfFileName;
        _presentation.UpdateChrome(state, _pageCount);
        _presentation.SetLoadingStatus();

        var loadId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _viewerLoadCompletion?.TrySetCanceled();
        _viewerLoadCompletion = completion;
        _activeLoadId = loadId;
        try
        {
            var options = JsonSerializer.Serialize(new
            {
                loadId,
                fileName = state.PdfFileName,
                pageNumber = Math.Max(1, state.PageNumber),
                pageOffsetRatio = Math.Clamp(state.PageOffsetRatio, 0, 1),
                zoomPercent = LecternPresentationCoordinator.ClosestZoom(state.ZoomPercent)
            }, JsonOptions);
            await InvokeScriptAsync($"if (!window.lecternHost) throw new Error('Lectern host is unavailable.'); window.lecternHost.beginLoad({options});", cancellationToken);
            await _assetStream.TransferAsync(asset, cancellationToken);
            await InvokeScriptAsync("window.lecternHost.commitLoad();", cancellationToken);
            await completion.Task.WaitAsync(ViewerLoadTimeout, cancellationToken);
            _loadedAssetId = asset.Id;
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException("Lectern transferred the PDF but PDF.js did not confirm that its pages were rendered.", exception);
        }
        finally
        {
            if (ReferenceEquals(_viewerLoadCompletion, completion))
            {
                _viewerLoadCompletion = null;
                _activeLoadId = null;
            }
        }
    }

    private Task SendThemeAsync(IReadOnlyDictionary<string, string> colors)
    {
        var json = JsonSerializer.Serialize(colors, JsonOptions);
        return InvokeScriptAsync($"window.lecternHost && window.lecternHost.setTheme({json});");
    }

    private async Task InvokeScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        _webViewLifecycle.EnsureViewerStarted();
        await _webViewLifecycle.InvokeScriptAsync(script, cancellationToken);
    }
}
