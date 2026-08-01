using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Docking;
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
    private readonly UiThemeService _themeService;
    private readonly AvaloniaDialogService _dialogs;
    private readonly ApplicationErrorHandler _errors;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly DispatcherTimer _autosaveTimer;
    private readonly DispatcherTimer _editorThemeTimer;
    private readonly ToolPanelManager _toolPanels;
    private readonly LecternView _lecternView;
    private bool _allowClose;
    private bool _closePromptActive;
    private bool _syncingToolbar = true;
    private bool _colorPickersReady;
    private bool _started;
    private bool _disposed;

    public MainWindow()
    {
        InitializeComponent();

        _themeService = new UiThemeService();
        _themeService.ApplyStoredTheme();
        UpdateThemeMenuHeaders();

        var paths = new AppPaths();
        _dialogs = new AvaloniaDialogService(this);
        _errors = new ApplicationErrorHandler(_dialogs, paths);
        _editorGateway = new NativeWebEditorGateway(_errors);
        _editorThemeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _editorThemeTimer.Tick += OnEditorThemeTimerTick;
        _themeService.ThemeChanged += OnThemeChanged;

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
        _viewModel.ToolPanelRequested += OnToolPanelRequested;
        _lecternView = new LecternView(session, _dialogs, _errors);

        _toolPanels = new ToolPanelManager(
            this,
            LeftToolHost,
            TopToolHost,
            RightToolHost,
            BottomToolHost,
            HiddenToolPanelParking,
            WorkspaceGrid.ColumnDefinitions[0],
            WorkspaceGrid.ColumnDefinitions[1],
            WorkspaceGrid.ColumnDefinitions[3],
            WorkspaceGrid.ColumnDefinitions[4],
            WorkspaceGrid.RowDefinitions[0],
            WorkspaceGrid.RowDefinitions[1],
            WorkspaceGrid.RowDefinitions[3],
            WorkspaceGrid.RowDefinitions[4]);
        _toolPanels.Register("navigator", "Navigation", new DocumentNavigatorView(_viewModel, _errors), ToolPanelPlacement.Left, 260);
        _toolPanels.Register("dictionary", "Dictionary", new DictionaryView(_viewModel), ToolPanelPlacement.Right, 320);
        _toolPanels.Register("lectern", "Lectern", _lecternView, ToolPanelPlacement.Right, 620);
        _toolPanels.LayoutChanged += OnToolPanelLayoutChanged;
        UpdateToolPanelMenuHeaders();

        SyncToolbarFromViewModel();
        _colorPickersReady = true;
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
            _toolPanels.Initialize();
            UpdateToolPanelMenuHeaders();
            _editorGateway.Attach(EditorWebView, EditorAssetLocator.GetEditorUri());
            ApplyEditorTheme();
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
        _editorThemeTimer.Stop();
        _editorThemeTimer.Tick -= OnEditorThemeTimerTick;
        Opened -= OnOpened;
        Closed -= OnClosed;
        Dispatcher.UIThread.UnhandledException -= OnUnhandledUiException;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.ToolPanelRequested -= OnToolPanelRequested;
        _themeService.ThemeChanged -= OnThemeChanged;
        _toolPanels.LayoutChanged -= OnToolPanelLayoutChanged;
        _toolPanels.Dispose();
        _lecternView.Dispose();
        _editorGateway.Dispose();
        GC.SuppressFinalize(this);
    }


    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var updatesToolbar = e.PropertyName is nameof(MainWindowViewModel.SelectedParagraphRole)
            or nameof(MainWindowViewModel.SelectedFontFamily)
            or nameof(MainWindowViewModel.SelectedFontSize)
            or nameof(MainWindowViewModel.SelectedTextColor)
            or nameof(MainWindowViewModel.SelectedHighlightColor)
            or nameof(MainWindowViewModel.ZoomPercent);
        if (!updatesToolbar) return;

        if (Dispatcher.UIThread.CheckAccess()) SyncToolbarFromViewModel();
        else Dispatcher.UIThread.Post(SyncToolbarFromViewModel);
    }

    private void SyncToolbarFromViewModel()
    {
        _syncingToolbar = true;
        try
        {
            ParagraphRoleBox.SelectedItem = _viewModel.SelectedParagraphRole;
            FontFamilyBox.SelectedItem = _viewModel.SelectedFontFamily;
            FontSizeBox.SelectedItem = _viewModel.SelectedFontSize;
            if (TryParseCssColor(_viewModel.SelectedTextColor, out var textColor))
            {
                TextColorPicker.Color = textColor;
                TextColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(textColor);
            }

            if (TryParseCssColor(_viewModel.SelectedHighlightColor, out var highlightColor))
            {
                HighlightColorPicker.Color = highlightColor;
                HighlightColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(highlightColor);
            }

            ZoomBox.SelectedItem = _viewModel.ZoomPercent;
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
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (_closePromptActive)
        {
            return;
        }

        _closePromptActive = true;
        try
        {
            await _lecternView.FlushStateAsync();
            if (!await _viewModel.HasUnsavedChangesAsync())
            {
                _toolPanels.PrepareOwnerClose();
                _allowClose = true;
                Close();
                return;
            }

            var choice = await _dialogs.ShowSaveBeforeExitAsync();
            var shouldClose = choice switch
            {
                SaveBeforeExitChoice.Save => await _viewModel.SaveBeforeCloseAsync(),
                SaveBeforeExitChoice.Discard => true,
                _ => false
            };

            if (shouldClose)
            {
                _toolPanels.PrepareOwnerClose();
                _allowClose = true;
                Close();
            }
        }
        catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
        {
            _errors.Report(exception, "close MERD");
        }
        finally
        {
            _closePromptActive = false;
        }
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

    private void OnTextColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_colorPickersReady && !_syncingToolbar)
        {
            TextColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(e.NewColor);
            _viewModel.SetTextColor(ToCssColor(e.NewColor));
        }
    }

    private void OnHighlightColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_colorPickersReady && !_syncingToolbar)
        {
            HighlightColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(e.NewColor);
            _viewModel.SetHighlight(ToCssColor(e.NewColor));
        }
    }


    private void OnClearHighlightClick(object? sender, RoutedEventArgs e)
        => _viewModel.SetHighlight(null);

    private static string ToCssColor(global::Avalonia.Media.Color color)
        => FormattableString.Invariant($"#{color.R:X2}{color.G:X2}{color.B:X2}");

    private static bool TryParseCssColor(string? value, out global::Avalonia.Media.Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var hex = value.Trim().TrimStart('#');
        if (hex.Length != 6 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var rgb))
        {
            return false;
        }

        color = global::Avalonia.Media.Color.FromRgb(
            (byte)((rgb >> 16) & 0xFF),
            (byte)((rgb >> 8) & 0xFF),
            (byte)(rgb & 0xFF));
        return true;
    }

    private void OnZoomSelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && ZoomBox.SelectedItem is double zoom)
        {
            _viewModel.SetZoom(zoom);
        }
    }

    private void OnZoom100Click(object? sender, RoutedEventArgs e) => _viewModel.SetZoom(100);

    private void OnToggleNavigatorClick(object? sender, RoutedEventArgs e)
        => _toolPanels.Toggle("navigator");

    private void OnToggleDictionaryClick(object? sender, RoutedEventArgs e)
        => _toolPanels.Toggle("dictionary");

    private void OnToggleLecternClick(object? sender, RoutedEventArgs e)
        => _toolPanels.Toggle("lectern");

    private void OnResetPanelLayoutClick(object? sender, RoutedEventArgs e)
        => _toolPanels.ResetLayout();

    private void OnToolPanelRequested(object? sender, ToolPanelRequestedEventArgs e)
    {
        void Show() => _toolPanels.Show(e.PanelId);
        if (Dispatcher.UIThread.CheckAccess()) Show();
        else Dispatcher.UIThread.Post(Show);
    }

    private void OnToolPanelLayoutChanged(object? sender, EventArgs e)
        => UpdateToolPanelMenuHeaders();

    private void UpdateToolPanelMenuHeaders()
    {
        NavigatorPanelMenuItem.Header = _toolPanels.IsVisible("navigator") ? "✓ Navigation" : "Navigation";
        DictionaryPanelMenuItem.Header = _toolPanels.IsVisible("dictionary") ? "✓ Dictionary" : "Dictionary";
        LecternPanelMenuItem.Header = _toolPanels.IsVisible("lectern") ? "✓ Lectern" : "Lectern";
    }

    private void OnModernThemeClick(object? sender, RoutedEventArgs e)
    {
        _themeService.Apply(MerdUiTheme.Modern);
        UpdateThemeMenuHeaders();
    }

    private async void OnCustomizedThemeClick(object? sender, RoutedEventArgs e)
    {
        if (_themeService.HasCustomizedPalette)
        {
            _themeService.Apply(MerdUiTheme.Customized);
            UpdateThemeMenuHeaders();
            return;
        }

        await ShowCustomizationDialogAsync();
    }

    private async void OnCustomizeColorsClick(object? sender, RoutedEventArgs e)
        => await ShowCustomizationDialogAsync();

    private async Task ShowCustomizationDialogAsync()
    {
        var dialog = new UiCustomizationWindow(_themeService);
        await dialog.ShowDialog<bool>(this);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        void Apply()
        {
            UpdateThemeMenuHeaders();
            _editorThemeTimer.Stop();
            _editorThemeTimer.Start();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Apply();
        }
        else
        {
            Dispatcher.UIThread.Post(Apply);
        }
    }

    private void OnEditorThemeTimerTick(object? sender, EventArgs e)
    {
        _editorThemeTimer.Stop();
        ApplyEditorTheme();
    }

    private void ApplyEditorTheme()
    {
        var palette = _themeService.CreateEditorPalette();
        _editorGateway.SetTheme(palette);
        _lecternView.SetTheme(palette);
    }

    private void UpdateThemeMenuHeaders()
    {
        ModernThemeMenuItem.Header = _themeService.CurrentTheme == MerdUiTheme.Modern
            ? "✓ Modern"
            : "Modern";
        CustomizedThemeMenuItem.Header = _themeService.CurrentTheme == MerdUiTheme.Customized
            ? "✓ Customized"
            : "Customized";
    }

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

}
