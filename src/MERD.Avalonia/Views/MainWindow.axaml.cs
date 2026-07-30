using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.ImportExport.Docx;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;
using MERD.Infrastructure.Platform;
using MERD.Infrastructure.Storage;
using MERD.Presentation.ViewModels;

namespace MERD.Avalonia.Views;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly MainWindowViewModel _viewModel;
    private readonly AvaloniaDialogService _dialogs;
    private readonly ApplicationErrorHandler _errors;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly DispatcherTimer _autosaveTimer;
    private bool _allowClose;
    private bool _syncingToolbar = true;
    private bool _started;
    private bool _disposed;

    public MainWindow()
    {
        InitializeComponent();

        var paths = new AppPaths();
        _dialogs = new AvaloniaDialogService(this);
        _errors = new ApplicationErrorHandler(_dialogs, paths);
        _editorGateway = new NativeWebEditorGateway(_errors);

        var session = new DocumentSession();
        var repository = new MerdPackageRepository();
        var clock = new SystemClock();
        var autosaveStore = new AutosaveStore(paths, repository);
        var documents = new DocumentService(session, repository, clock);
        var structure = new DocumentStructureService(session);
        var assets = new AssetService(session);
        var autosave = new AutosaveCoordinator(session, autosaveStore, clock);
        IDocumentImporter[] importers = [new MarkdownImporter(), new DocxImporter()];
        IDocumentExporter[] exporters = [new MarkdownExporter(), new PdfExporter()];
        var conversion = new ImportExportCoordinator(importers, exporters, session);

        _viewModel = new MainWindowViewModel(
            session,
            documents,
            structure,
            assets,
            conversion,
            autosave,
            _dialogs,
            _dialogs,
            _errors,
            _editorGateway);

        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        SyncToolbarFromViewModel();
        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _autosaveTimer.Tick += async (_, _) => await _errors.RunAsync("autosave", _viewModel.AutosaveAsync, notifyUser: false);

        Dispatcher.UIThread.UnhandledException += OnUnhandledUiException;
        Opened += OnOpened;
        Closed += OnClosed;
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (_started) return;
        _started = true;
        await _errors.RunAsync("start MERD", async () =>
        {
            _editorGateway.Attach(EditorWebView, EditorAssetLocator.GetEditorUri());
            await _viewModel.InitializeAsync();
            SyncToolbarFromViewModel();
            _autosaveTimer.Start();
        });
    }

    private void OnClosed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _autosaveTimer.Stop();
        Opened -= OnOpened;
        Closed -= OnClosed;
        Dispatcher.UIThread.UnhandledException -= OnUnhandledUiException;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _editorGateway.Dispose();
        GC.SuppressFinalize(this);
    }


    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainWindowViewModel.SelectedParagraphRole)
            or nameof(MainWindowViewModel.SelectedFontFamily)
            or nameof(MainWindowViewModel.SelectedFontSize)
            or nameof(MainWindowViewModel.ZoomPercent)))
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            SyncToolbarFromViewModel();
        }
        else
        {
            Dispatcher.UIThread.Post(SyncToolbarFromViewModel);
        }
    }

    private void SyncToolbarFromViewModel()
    {
        _syncingToolbar = true;
        try
        {
            ParagraphRoleBox.SelectedItem = _viewModel.SelectedParagraphRole;
            FontFamilyBox.SelectedItem = _viewModel.SelectedFontFamily;
            FontSizeBox.SelectedItem = _viewModel.SelectedFontSize;
            ZoomSlider.Value = _viewModel.ZoomPercent;
        }
        finally
        {
            _syncingToolbar = false;
        }
    }

    private void OnUnhandledUiException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _errors.Report(e.Exception, "handle an unexpected UI error");
        if (ApplicationErrorHandler.IsRecoverable(e.Exception))
        {
            e.Handled = true;
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;

        try
        {
            if (await _viewModel.RequestCloseAsync())
            {
                _allowClose = true;
                Close();
            }
        }
        catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
        {
            _errors.Report(exception, "close MERD");
        }
    }

    private async void OnDocumentTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DocumentTree.SelectedItem is DocumentNodeViewModel node)
            await _errors.RunAsync("navigate to page", () => _viewModel.NavigateAsync(node));
    }

    private void OnParagraphRoleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && ParagraphRoleBox.SelectedItem is string value)
            _viewModel.SetParagraphRole(value);
    }

    private void OnFontFamilyChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && FontFamilyBox.SelectedItem is string value)
            _viewModel.SetFontFamily(value);
    }

    private void OnFontSizeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && FontSizeBox.SelectedItem is double value)
            _viewModel.SetFontSize(value);
    }

    private async void OnTextColorClick(object? sender, RoutedEventArgs e)
    {
        var value = await _dialogs.PromptAsync("CSS color, for example #202020:", "#000000", "Text color");
        if (!string.IsNullOrWhiteSpace(value)) _viewModel.SetTextColor(value.Trim());
    }

    private async void OnHighlightClick(object? sender, RoutedEventArgs e)
    {
        var value = await _dialogs.PromptAsync("CSS color, for example #fff59d:", "#fff59d", "Highlight color");
        if (!string.IsNullOrWhiteSpace(value)) _viewModel.SetHighlight(value.Trim());
    }

    private void OnZoomChanged(object? sender, global::Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_syncingToolbar) _viewModel.SetZoom(e.NewValue);
    }

    private void OnZoom100Click(object? sender, RoutedEventArgs e) => _viewModel.SetZoom(100);
    private void OnToggleNavigatorClick(object? sender, RoutedEventArgs e) => _viewModel.ToggleNavigation();
    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnAboutClick(object? sender, RoutedEventArgs e)
        => await _dialogs.ShowInfoAsync(
            "MERD 0.2.2\nMinimal Editor for Rich Documents\n\nAvalonia + NativeWebView + Tiptap/ProseMirror\nLocal-first, modular and cross-platform.",
            "About MERD");
}
