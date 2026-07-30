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
    private readonly UiThemeService _themeService;
    private readonly AvaloniaDialogService _dialogs;
    private readonly ApplicationErrorHandler _errors;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly DispatcherTimer _autosaveTimer;
    private bool _allowClose;
    private bool _syncingToolbar = true;
    private bool _colorPickersReady;
    private double _navigationWidth = 260;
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
        UpdateNavigationLayout();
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
        var updatesToolbar = e.PropertyName is nameof(MainWindowViewModel.SelectedParagraphRole)
            or nameof(MainWindowViewModel.SelectedFontFamily)
            or nameof(MainWindowViewModel.SelectedFontSize)
            or nameof(MainWindowViewModel.SelectedTextColor)
            or nameof(MainWindowViewModel.SelectedHighlightColor)
            or nameof(MainWindowViewModel.ZoomPercent);
        var updatesNavigation = e.PropertyName is nameof(MainWindowViewModel.IsNavigationVisible);

        if (!updatesToolbar && !updatesNavigation)
        {
            return;
        }

        void ApplyChanges()
        {
            if (updatesToolbar)
            {
                SyncToolbarFromViewModel();
            }

            if (updatesNavigation)
            {
                UpdateNavigationLayout();
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyChanges();
        }
        else
        {
            Dispatcher.UIThread.Post(ApplyChanges);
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

    private void OnZoomChanged(object? sender, global::Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_syncingToolbar) _viewModel.SetZoom(e.NewValue);
    }

    private void OnZoom100Click(object? sender, RoutedEventArgs e) => _viewModel.SetZoom(100);

    private void OnToggleNavigatorClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.IsNavigationVisible)
        {
            RememberNavigationWidth();
        }

        _viewModel.ToggleNavigation();
        UpdateNavigationLayout();
    }

    private void RememberNavigationWidth()
    {
        var actualWidth = WorkspaceGrid.ColumnDefinitions[0].ActualWidth;
        if (actualWidth >= 200)
        {
            _navigationWidth = Math.Clamp(actualWidth, 200, 420);
        }
    }

    private void UpdateNavigationLayout()
    {
        if (_viewModel.IsNavigationVisible)
        {
            WorkspaceGrid.ColumnDefinitions[0].MinWidth = 200;
            WorkspaceGrid.ColumnDefinitions[0].MaxWidth = 420;
            WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(_navigationWidth);
            WorkspaceGrid.ColumnDefinitions[1].Width = new GridLength(5);
        }
        else
        {
            WorkspaceGrid.ColumnDefinitions[0].MinWidth = 0;
            WorkspaceGrid.ColumnDefinitions[0].MaxWidth = 0;
            WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(0);
            WorkspaceGrid.ColumnDefinitions[1].Width = new GridLength(0);
        }
    }


    private void OnModernThemeClick(object? sender, RoutedEventArgs e)
    {
        _themeService.Apply(MerdUiTheme.Modern);
        UpdateThemeMenuHeaders();
    }

    private void OnClassicThemeClick(object? sender, RoutedEventArgs e)
    {
        _themeService.Apply(MerdUiTheme.WindowsXp);
        UpdateThemeMenuHeaders();
    }

    private void UpdateThemeMenuHeaders()
    {
        var classic = _themeService.CurrentTheme == MerdUiTheme.WindowsXp;
        ModernThemeMenuItem.Header = classic ? "Modern" : "✓ Modern";
        ClassicThemeMenuItem.Header = classic ? "✓ Windows XP-like" : "Windows XP-like";
    }

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

}
