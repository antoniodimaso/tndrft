using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.UI.Contracts;

namespace MERD.Avalonia.PluginAdapters.Lectern;

public sealed partial class LecternView : UserControl, IToolPanelHeaderActionProvider, IToolPanelReparentingAware,
    IToolPanelVisibilityAware, IMerdStateFlushParticipant, IMerdThemeParticipant, IDisposable
{
    private readonly LecternDocumentController _document;
    private readonly LecternWebViewLifecycleCoordinator _webViewLifecycle;
    private readonly LecternPresentationCoordinator _presentation;
    private readonly LecternWorkflowCoordinator _workflow;

    public LecternView(
        DocumentSession session,
        AssetService assets,
        IFileDialogService files,
        IErrorHandler errors,
        IEmbeddedWebAssetProvider webAssets)
    {
        _document = new LecternDocumentController(session, assets);

        InitializeComponent();
        _webViewLifecycle = new LecternWebViewLifecycleCoordinator(LecternWebView, webAssets.GetLecternUri(), errors);
        var tasks = new UiTaskRunner(errors);
        var assetStream = new LecternAssetStreamCoordinator(
            (script, cancellationToken) => _webViewLifecycle.InvokeScriptAsync(script, cancellationToken));
        LecternWorkflowCoordinator? workflow = null;
        _presentation = new LecternPresentationCoordinator(
            PdfNameText,
            PageStatusText,
            LecternZoomBox,
            () => _document.State,
            _document.PersistState,
            () => workflow?.IsReady == true,
            () => workflow?.LoadedAssetId,
            async script =>
            {
                _webViewLifecycle.EnsureViewerStarted();
                await _webViewLifecycle.InvokeScriptAsync(script);
            },
            tasks);
        workflow = new LecternWorkflowCoordinator(
            _document,
            files,
            errors,
            tasks,
            _webViewLifecycle,
            assetStream,
            _presentation);
        _workflow = workflow;

        LecternZoomBox.ItemsSource = LecternPresentationCoordinator.ZoomLevels;
        _presentation.SetZoomSelection(_document.State.ZoomPercent);

        _document.DocumentChanged += _workflow.OnDocumentChanged;
        LecternWebView.WebMessageReceived += _workflow.OnWebMessageReceived;
        _webViewLifecycle.NavigationReady += _workflow.OnNavigationReady;
        _webViewLifecycle.NavigationReplaced += _workflow.OnNavigationReplaced;
        _presentation.UpdateChrome(_document.State, 0);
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

    public void OnPanelHiding() => _workflow.OnPanelHiding();

    public void OnPanelShown() => _workflow.OnPanelShown();

    public void SetTheme(IReadOnlyDictionary<string, string> colors) => _workflow.SetTheme(colors);

    public Task FlushStateAsync(CancellationToken cancellationToken = default)
        => _workflow.FlushStateAsync(cancellationToken);

    private async void OnOpenPdfClick(object? sender, RoutedEventArgs e)
        => await _workflow.RunOpenPdfAsync();

    private void OnZoomSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => _presentation.HandleZoomSelectionChanged(sender, e);

    public void Dispose()
    {
        _document.DocumentChanged -= _workflow.OnDocumentChanged;
        LecternWebView.WebMessageReceived -= _workflow.OnWebMessageReceived;
        _webViewLifecycle.NavigationReady -= _workflow.OnNavigationReady;
        _webViewLifecycle.NavigationReplaced -= _workflow.OnNavigationReplaced;
        _workflow.Dispose();
    }
}
