using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Domain.Assets;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Extensibility.Contracts;
using MERD.UI.Contracts;

namespace MERD.Plugin.Lectern.Views;

public sealed partial class LecternView : UserControl, IToolPanelHeaderActionProvider, IToolPanelReparentingAware,
    IToolPanelVisibilityAware, IMerdStateFlushParticipant, IMerdThemeParticipant, IDisposable
{
    private static readonly int[] ZoomLevels = [25, 50, 75, 85, 100, 125, 150, 175, 200];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const long MaximumPdfBytes = DomainRules.MaxAssetBytes;
    private const int TransferChunkBytes = 64 * 1024;
    private const int ViewerReadyAttempts = 120;
    private static readonly TimeSpan ViewerReadyRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ViewerLoadTimeout = TimeSpan.FromSeconds(60);

    private readonly DocumentSession _session;
    private readonly AssetService _assets;
    private readonly IFileDialogService _files;
    private readonly IErrorHandler _errors;
    private readonly Uri _viewerUri;
    private readonly SemaphoreSlim _scriptLock = new(1, 1);
    private LecternState _state;
    private CancellationTokenSource? _loadCancellation;
    private TaskCompletionSource<bool>? _stateSnapshotCompletion;
    private TaskCompletionSource<bool>? _viewerLoadCompletion;
    private TaskCompletionSource<bool> _navigationCompletion = CreateNavigationCompletion();
    private IReadOnlyDictionary<string, string>? _pendingTheme;
    private Guid _documentId;
    private Guid? _loadedAssetId;
    private string? _activeLoadId;
    private string? _viewerStartupError;
    private bool _ready;
    private bool _viewerStarted;
    private bool _navigationCompleted;
    private bool _trustedNavigation;
    private int _loadsWaitingForReady;
    private bool _syncingZoom;
    private bool _disposed;
    private int _pageCount;

    public LecternView(
        DocumentSession session,
        AssetService assets,
        IFileDialogService files,
        IErrorHandler errors,
        IEmbeddedWebAssetProvider webAssets)
    {
        _session = session;
        _assets = assets;
        _files = files;
        _errors = errors;
        _viewerUri = webAssets.GetLecternUri();
        _documentId = session.Snapshot.DocumentId;
        _state = LecternDocumentStateStore.Read(session.Snapshot.Project.Document);

        InitializeComponent();
        LecternZoomBox.ItemsSource = ZoomLevels;
        SetZoomSelection(_state.ZoomPercent);

        session.StateChanged += OnSessionStateChanged;
        LecternWebView.NavigationCompleted += OnNavigationCompleted;
        LecternWebView.WebMessageReceived += OnWebMessageReceived;
        LecternWebView.NavigationStarted += OnNavigationStarted;
        LecternWebView.NewWindowRequested += OnNewWindowRequested;
        LecternWebView.Loaded += OnWebViewLoaded;
        UpdateChrome(_state);
    }

    public Control CreateHeaderAction()
    {
        var button = new Button
        {
            Content = "Open PDF...",
            Margin = new global::Avalonia.Thickness(2),
            Padding = new global::Avalonia.Thickness(8, 3),
            MinHeight = 24
        };
        button.Classes.Add("tool-panel-command");
        ToolTip.SetTip(button, "Open PDF");
        button.Click += OnOpenPdfClick;
        return button;
    }

    public IDisposable BeginReparenting() => LecternWebView.BeginReparenting();

    public void OnPanelHiding()
    {
        if (_ready && _loadedAssetId is not null)
        {
            Forget(InvokeScriptAsync("window.lecternHost && window.lecternHost.requestState();"), "save Lectern position");
        }
    }

    public void OnPanelShown()
    {
        EnsureViewerStarted();
        if (!_ready)
        {
            // InvokeScriptAsync waits for NavigationCompleted, so showing the
            // panel during initial navigation cannot race the native WebView.
            Forget(RequestLecternReadyAsync(), "initialize Lectern bridge");
        }
    }

    public void SetTheme(IReadOnlyDictionary<string, string> colors)
    {
        _pendingTheme = new Dictionary<string, string>(colors, StringComparer.Ordinal);
        if (_ready)
        {
            Forget(SendThemeAsync(_pendingTheme), "apply Lectern theme");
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

    private async void OnOpenPdfClick(object? sender, RoutedEventArgs e)
        => await _errors.RunAsync("open a PDF in Lectern", OpenPdfAsync);

    private async Task OpenPdfAsync()
    {
        var path = await _files.OpenPdfAsync();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var preparedAsset = await _assets.PrepareFileAsync(path);
        if (preparedAsset.Data.Length <= 0 || preparedAsset.Data.Length > MaximumPdfBytes)
        {
            throw new InvalidDataException("Lectern supports PDF files between 1 byte and 100 MiB.");
        }

        var state = CurrentState();
        var previousAssetId = state.PdfAssetId;
        var candidate = new LecternState
        {
            PdfAssetId = preparedAsset.Id,
            PdfFileName = preparedAsset.FileName,
            PageNumber = 1,
            PageOffsetRatio = 0,
            ZoomPercent = 100
        };

        try
        {
            await LoadPdfAsync(candidate, preparedAsset);
        }
        catch
        {
            // Do not persist or continue displaying a selection that PDF.js did
            // not actually open. The viewer itself retains the detailed error.
            UpdateChrome(state);
            throw;
        }

        var committedAsset = _assets.CommitPrepared(preparedAsset);
        state.PdfAssetId = committedAsset.Id;
        state.PdfFileName = candidate.PdfFileName;
        state.PageNumber = candidate.PageNumber;
        state.PageOffsetRatio = candidate.PageOffsetRatio;
        state.ZoomPercent = candidate.ZoomPercent;
        PersistState();
        RemoveReplacedPdfAsset(previousAssetId, committedAsset.Id);
        UpdateChrome(state);
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        void Sync()
        {
            var document = _session.Snapshot.Project.Document;
            if (document.Id == _documentId)
            {
                return;
            }

            _documentId = document.Id;
            _loadedAssetId = null;
            _pageCount = 0;
            _state = LecternDocumentStateStore.Read(document);
            UpdateChrome(_state);
            if (_ready)
            {
                Forget(LoadPdfAsync(_state), "restore Lectern PDF");
            }
        }

        if (Dispatcher.UIThread.CheckAccess()) Sync();
        else Dispatcher.UIThread.Post(Sync);
    }

    private void OnWebViewLoaded(object? sender, RoutedEventArgs e)
        => EnsureViewerStarted();

    private void EnsureViewerStarted()
    {
        if (_disposed || _viewerStarted)
        {
            return;
        }

        _navigationCompleted = false;
        _navigationCompletion = CreateNavigationCompletion();
        _viewerStarted = true;
        LecternWebView.Source = _viewerUri;
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            _viewerStarted = false;
            _navigationCompleted = false;
            _viewerStartupError = "The embedded Lectern viewer could not be loaded.";
            var exception = new InvalidOperationException(_viewerStartupError);
            _navigationCompletion.TrySetException(exception);
            _errors.Report(exception, "load Lectern");
            return;
        }

        _trustedNavigation = LecternWebView.Source is { } source && IsViewerUri(source);
        _navigationCompleted = true;
        _navigationCompletion.TrySetResult(true);

        // Ask for the ready handshake only after native navigation has completed.
        // The page also retries on its side, so neither bridge nor module timing can
        // silently leave Lectern in an uninitialized state.
        Forget(RequestLecternReadyAsync(), "initialize Lectern bridge");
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
        EnsureViewerStarted();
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
            Forget(SendThemeAsync(_pendingTheme), "apply Lectern theme");
        }
        if (firstReady && Volatile.Read(ref _loadsWaitingForReady) == 0)
        {
            Forget(LoadPdfAsync(CurrentState()), "restore Lectern PDF");
        }
    }

    private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (!_trustedNavigation)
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
                    PageStatusText.Text = "Loading...";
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
                        if (!CompleteViewerLoad(root, exception))
                        {
                            _errors.Report(exception, "initialize Lectern");
                        }
                        break;
                    }

                case "error":
                    {
                        _loadedAssetId = null;
                        _pageCount = 0;
                        PageStatusText.Text = "PDF error";
                        var message = ReadMessage(root, "PDF.js could not open the selected document.");
                        var exception = new InvalidOperationException(message);
                        if (!CompleteViewerLoad(root, exception))
                        {
                            _errors.Report(exception, "render a PDF in Lectern");
                        }
                        break;
                    }

                default:
                    throw new InvalidDataException($"Lectern sent an unsupported message type '{type ?? "<missing>"}'.");
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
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
        var loadId = root.TryGetProperty("loadId", out var loadIdElement)
            ? loadIdElement.GetString()
            : null;
        if (_viewerLoadCompletion is null || _activeLoadId is null)
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(loadId) && !string.Equals(loadId, _activeLoadId, StringComparison.Ordinal))
        {
            // A superseded JavaScript load may finish after a newer request. Ignore it.
            return true;
        }

        if (exception is null)
        {
            _viewerLoadCompletion.TrySetResult(true);
        }
        else
        {
            _viewerLoadCompletion.TrySetException(exception);
        }
        return true;
    }

    private void ApplyViewerState(JsonElement root)
    {
        if (root.TryGetProperty("pageCount", out var pageCountElement) && pageCountElement.TryGetInt32(out var pageCount))
        {
            _pageCount = Math.Max(0, pageCount);
        }

        var state = CurrentState();
        var changed = false;
        if (root.TryGetProperty("pageNumber", out var pageElement) && pageElement.TryGetInt32(out var pageNumber))
        {
            pageNumber = Math.Max(1, pageNumber);
            if (state.PageNumber != pageNumber)
            {
                state.PageNumber = pageNumber;
                changed = true;
            }
        }
        if (root.TryGetProperty("pageOffsetRatio", out var offsetElement) && offsetElement.TryGetDouble(out var offset))
        {
            offset = Math.Clamp(offset, 0, 1);
            if (Math.Abs(state.PageOffsetRatio - offset) > 0.002)
            {
                state.PageOffsetRatio = offset;
                changed = true;
            }
        }
        if (root.TryGetProperty("zoomPercent", out var zoomElement) && zoomElement.TryGetDouble(out var zoom))
        {
            zoom = ClosestZoom(zoom);
            if (Math.Abs(state.ZoomPercent - zoom) > 0.1)
            {
                state.ZoomPercent = zoom;
                changed = true;
            }
            SetZoomSelection(zoom);
        }

        UpdatePageStatus(state.PageNumber);
        if (changed)
        {
            PersistState();
        }
        _stateSnapshotCompletion?.TrySetResult(true);
    }

    private async Task LoadPdfAsync(LecternState state, ProjectAsset? preparedAsset = null)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = new CancellationTokenSource();
        var cancellationToken = _loadCancellation.Token;

        await EnsureLecternReadyAsync(cancellationToken);

        var asset = preparedAsset ?? (state.PdfAssetId is { } assetId ? _session.Snapshot.Project.FindAsset(assetId) : null);
        if (asset is null)
        {
            _loadedAssetId = null;
            _pageCount = 0;
            UpdateChrome(state);
            await InvokeScriptAsync("window.lecternHost && window.lecternHost.clear();", cancellationToken);
            return;
        }

        if (asset.Data.Length <= 0 || asset.Data.Length > MaximumPdfBytes)
        {
            throw new InvalidDataException("Lectern supports PDF files between 1 byte and 100 MiB.");
        }

        state.PdfAssetId = asset.Id;
        state.PdfFileName = string.IsNullOrWhiteSpace(state.PdfFileName) ? asset.FileName : state.PdfFileName;
        UpdateChrome(state);
        PageStatusText.Text = "Loading...";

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
                zoomPercent = ClosestZoom(state.ZoomPercent)
            }, JsonOptions);
            await InvokeScriptAsync(
                $"if (!window.lecternHost) throw new Error('Lectern host is unavailable.'); window.lecternHost.beginLoad({options});",
                cancellationToken);

            for (var offset = 0; offset < asset.Data.Length; offset += TransferChunkBytes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = Math.Min(TransferChunkBytes, asset.Data.Length - offset);
                var base64 = Convert.ToBase64String(asset.Data.Span.Slice(offset, count));
                var encoded = JsonSerializer.Serialize(base64, JsonOptions);
                await InvokeScriptAsync($"window.lecternHost.appendChunk({encoded});", cancellationToken);
            }
            await InvokeScriptAsync("window.lecternHost.commitLoad();", cancellationToken);
            await completion.Task.WaitAsync(ViewerLoadTimeout, cancellationToken);
            _loadedAssetId = asset.Id;
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException(
                "Lectern transferred the PDF but PDF.js did not confirm that its pages were rendered.",
                exception);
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

    private void OnZoomSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingZoom || LecternZoomBox.SelectedItem is not int zoom)
        {
            return;
        }

        var state = CurrentState();
        if (Math.Abs(state.ZoomPercent - zoom) > 0.1)
        {
            state.ZoomPercent = zoom;
            PersistState();
        }
        if (_ready && _loadedAssetId is not null)
        {
            Forget(InvokeScriptAsync($"window.lecternHost && window.lecternHost.setZoom({zoom});"), "change Lectern zoom");
        }
    }

    private void SetZoomSelection(double zoom)
    {
        _syncingZoom = true;
        try
        {
            LecternZoomBox.SelectedItem = (int)ClosestZoom(zoom);
        }
        finally
        {
            _syncingZoom = false;
        }
    }

    private void UpdateChrome(LecternState state)
    {
        PdfNameText.Text = string.IsNullOrWhiteSpace(state.PdfFileName) ? "No PDF open" : state.PdfFileName;
        SetZoomSelection(state.ZoomPercent);
        UpdatePageStatus(state.PageNumber);
    }

    private void UpdatePageStatus(int pageNumber)
        => PageStatusText.Text = _pageCount > 0 ? $"Page {Math.Clamp(pageNumber, 1, _pageCount)} / {_pageCount}" : string.Empty;

    private LecternState CurrentState()
        => _state;

    private void PersistState()
    {
        var result = _session.Execute(LecternDocumentStateStore.CreateWriteCommand(_state));
        if (!result.Succeeded) throw new InvalidDataException(result.Error ?? "Lectern state could not be persisted.");
    }

    private void RemoveReplacedPdfAsset(Guid? previousAssetId, Guid currentAssetId)
    {
        if (previousAssetId is not { } previous || previous == currentAssetId)
        {
            return;
        }
        _session.Execute(new RemoveUnreferencedAssetCommand(previous));
    }

    private static double ClosestZoom(double value)
        => ZoomLevels.MinBy(level => Math.Abs(level - (double.IsFinite(value) ? value : 100)));

    private async Task SendThemeAsync(IReadOnlyDictionary<string, string> colors)
    {
        var json = JsonSerializer.Serialize(colors, JsonOptions);
        await InvokeScriptAsync($"window.lecternHost && window.lecternHost.setTheme({json});");
    }

    private async Task InvokeScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        EnsureViewerStarted();
        var navigation = _navigationCompletion;
        await navigation.Task.WaitAsync(cancellationToken);

        await _scriptLock.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_navigationCompleted || !ReferenceEquals(navigation, _navigationCompletion))
            {
                throw new OperationCanceledException("Lectern navigation changed before the script could run.", cancellationToken);
            }
            await LecternWebView.InvokeScript(script);
        }
        finally
        {
            _scriptLock.Release();
        }
    }

    private static TaskCompletionSource<bool> CreateNavigationCompletion()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        _trustedNavigation = false;
        var request = e.Request;
        if (request is null || !IsViewerUri(request))
        {
            e.Cancel = true;
            if (request is not null && IsExternal(request))
            {
                OpenExternal(request);
            }
            else
            {
                _errors.Report(
                    new InvalidOperationException("Lectern blocked navigation outside its packaged viewer."),
                    "validate Lectern navigation",
                    notifyUser: false);
            }
            return;
        }
        _trustedNavigation = true;

        var replacingLoadedPage = _navigationCompleted;
        _ready = false;
        _navigationCompleted = false;
        if (_navigationCompletion.Task.IsCompleted)
        {
            _navigationCompletion = CreateNavigationCompletion();
        }
        _viewerStartupError = null;
        if (replacingLoadedPage)
        {
            _viewerLoadCompletion?.TrySetCanceled();
            _loadCancellation?.Cancel();
        }
    }

    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (e.Request is { } request && IsExternal(request))
        {
            OpenExternal(request);
        }
    }

    private bool IsViewerUri(Uri candidate)
        => Uri.Compare(
            candidate,
            _viewerUri,
            UriComponents.AbsoluteUri,
            UriFormat.SafeUnescaped,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0;

    private static bool IsExternal(Uri uri)
        => uri.Scheme is "http" or "https" or "mailto";

    private void OpenExternal(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _errors.Report(exception, "open a PDF hyperlink");
        }
    }

    private async void Forget(Task task, string operation)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            // A newer PDF/document superseded this operation.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            _errors.Report(exception, operation);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _session.StateChanged -= OnSessionStateChanged;
        LecternWebView.NavigationCompleted -= OnNavigationCompleted;
        LecternWebView.WebMessageReceived -= OnWebMessageReceived;
        LecternWebView.NavigationStarted -= OnNavigationStarted;
        LecternWebView.NewWindowRequested -= OnNewWindowRequested;
        LecternWebView.Loaded -= OnWebViewLoaded;
        _viewerLoadCompletion?.TrySetCanceled();
        _navigationCompletion.TrySetCanceled();
        _scriptLock.Dispose();
    }
}
