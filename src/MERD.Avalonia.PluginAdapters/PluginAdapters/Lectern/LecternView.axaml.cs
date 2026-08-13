
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.UI.Contracts;

namespace MERD.Avalonia.PluginAdapters.Lectern;

public sealed partial class LecternView : UserControl, IToolPanelHeaderActionProvider, IToolPanelReparentingAware,
    IToolPanelVisibilityAware, IMerdStateFlushParticipant, IMerdThemeParticipant, IDisposable
{
    private static readonly int[] ZoomLevels = [25, 50, 75, 85, 100, 125, 150, 175, 200];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int TransferChunkBytes = 64 * 1024;
    private const int ViewerReadyAttempts = 120;
    private static readonly TimeSpan ViewerReadyRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ViewerLoadTimeout = TimeSpan.FromSeconds(60);

    private readonly LecternDocumentController _document;
    private readonly IFileDialogService _files;
    private readonly IErrorHandler _errors;
    private readonly Uri _viewerUri;
    private readonly SemaphoreSlim _scriptLock = new(1, 1);
    private LecternViewState _state;
    private CancellationTokenSource? _loadCancellation;
    private TaskCompletionSource<bool>? _stateSnapshotCompletion;
    private TaskCompletionSource<bool>? _viewerLoadCompletion;
    private TaskCompletionSource<bool> _navigationCompletion = CreateNavigationCompletion();
    private IReadOnlyDictionary<string, string>? _pendingTheme;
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
        _document = new LecternDocumentController(session, assets);
        _files = files;
        _errors = errors;
        _viewerUri = webAssets.GetLecternUri();
        _state = _document.State;

        InitializeComponent();
        LecternZoomBox.ItemsSource = ZoomLevels;
        SetZoomSelection(_state.ZoomPercent);

        _document.DocumentChanged += OnDocumentChanged;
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

        var state = CurrentState();
        var selection = await _document.PreparePdfAsync(path);

        try
        {
            await LoadPdfAsync(selection.Candidate, selection.Asset);
        }
        catch
        {
            // Do not persist or continue displaying a selection that PDF.js did
            // not actually open. The viewer itself retains the detailed error.
            UpdateChrome(state);
            throw;
        }

        _document.Commit(selection);
        _state = _document.State;
        UpdateChrome(_state);
    }

    private void OnDocumentChanged(object? sender, LecternViewState state)
    {
        void Sync()
        {
            _loadedAssetId = null;
            _pageCount = 0;
            _state = state;
            UpdateChrome(_state);
            if (_ready)
            {
                Forget(LoadPdfAsync(_state), "restore Lectern PDF");
            }
        }

        if (Dispatcher.UIThread.CheckAccess()) Sync();
        else Dispatcher.UIThread.Post(Sync);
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

    private void UpdateChrome(LecternViewState state)
    {
        PdfNameText.Text = string.IsNullOrWhiteSpace(state.PdfFileName) ? "No PDF open" : state.PdfFileName;
        SetZoomSelection(state.ZoomPercent);
        UpdatePageStatus(state.PageNumber);
    }

    private void UpdatePageStatus(int pageNumber)
        => PageStatusText.Text = _pageCount > 0 ? $"Page {Math.Clamp(pageNumber, 1, _pageCount)} / {_pageCount}" : string.Empty;

    private LecternViewState CurrentState()
        => _state;

    private void PersistState() => _document.PersistState();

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
        _document.DocumentChanged -= OnDocumentChanged;
        _document.Dispose();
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
