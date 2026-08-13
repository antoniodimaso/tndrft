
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
    private LecternViewState _state;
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
        _tasks = new UiTaskRunner(errors);
        _state = _document.State;

        InitializeComponent();
        _webViewLifecycle = new LecternWebViewLifecycleCoordinator(LecternWebView, webAssets.GetLecternUri(), errors);
        _assetStream = new LecternAssetStreamCoordinator(InvokeScriptAsync);
        _presentation = new LecternPresentationCoordinator(
            PdfNameText,
            PageStatusText,
            LecternZoomBox,
            CurrentState,
            PersistState,
            () => _ready,
            () => _loadedAssetId,
            script => InvokeScriptAsync(script),
            _tasks);
        LecternZoomBox.ItemsSource = LecternPresentationCoordinator.ZoomLevels;
        _presentation.SetZoomSelection(_state.ZoomPercent);

        _document.DocumentChanged += OnDocumentChanged;
        LecternWebView.WebMessageReceived += OnWebMessageReceived;
        _webViewLifecycle.NavigationReady += OnNavigationReady;
        _webViewLifecycle.NavigationReplaced += OnNavigationReplaced;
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
            _tasks.Run(InvokeScriptAsync("window.lecternHost && window.lecternHost.requestState();"), "save Lectern position");
        }
    }

    public void OnPanelShown()
    {
        _webViewLifecycle.EnsureViewerStarted();
        if (!_ready)
        {
            // InvokeScriptAsync waits for NavigationCompleted, so showing the
            // panel during initial navigation cannot race the native WebView.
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
                _tasks.Run(LoadPdfAsync(_state), "restore Lectern PDF");
            }
        }

        if (Dispatcher.UIThread.CheckAccess()) Sync();
        else Dispatcher.UIThread.Post(Sync);
    }

    private void OnZoomSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => _presentation.HandleZoomSelectionChanged(sender, e);

    private void SetZoomSelection(double zoom) => _presentation.SetZoomSelection(zoom);

    private void UpdateChrome(LecternViewState state)
        => _presentation.UpdateChrome(state, _pageCount);

    private void UpdatePageStatus(int pageNumber)
        => _presentation.UpdatePageStatus(pageNumber, _pageCount);

    private LecternViewState CurrentState()
        => _state;

    private void PersistState() => _document.PersistState();

    private static double ClosestZoom(double value)
        => LecternPresentationCoordinator.ClosestZoom(value);

    private async Task SendThemeAsync(IReadOnlyDictionary<string, string> colors)
    {
        var json = JsonSerializer.Serialize(colors, JsonOptions);
        await InvokeScriptAsync($"window.lecternHost && window.lecternHost.setTheme({json});");
    }

    private async Task InvokeScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        _webViewLifecycle.EnsureViewerStarted();
        await _webViewLifecycle.InvokeScriptAsync(script, cancellationToken);
    }

    private void OnNavigationReady(object? sender, EventArgs e)
        => _tasks.Run(RequestLecternReadyAsync(), "initialize Lectern bridge");

    private void OnNavigationReplaced(object? sender, EventArgs e)
    {
        _ready = false;
        _viewerStartupError = null;
        _viewerLoadCompletion?.TrySetCanceled();
        _loadCancellation?.Cancel();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _tasks.Dispose();
        _document.DocumentChanged -= OnDocumentChanged;
        _document.Dispose();
        LecternWebView.WebMessageReceived -= OnWebMessageReceived;
        _webViewLifecycle.NavigationReady -= OnNavigationReady;
        _webViewLifecycle.NavigationReplaced -= OnNavigationReplaced;
        _viewerLoadCompletion?.TrySetCanceled();
        _webViewLifecycle.Dispose();
    }
}
