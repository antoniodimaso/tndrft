using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Composition;
using MERD.Avalonia.Docking;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.Presentation.ViewModels;
using MERD.UI.Contracts;

namespace MERD.Avalonia.Views;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly MainWindowViewModel _viewModel;
    private readonly UiThemeService _themeService;
    private readonly IMessageService _messages;
    private readonly IErrorHandler _errors;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly IEmbeddedWebAssetProvider _webAssets;
    private readonly DispatcherTimer _editorThemeTimer;
    private readonly DesktopDocumentRecoveryCoordinator _documentRecovery;
    private readonly ToolPanelManager _toolPanels;
    private readonly IReadOnlyMerdPluginRegistry _plugins;
    private readonly IMerdPluginCatalog _pluginCatalog;
    private readonly PluginUiCoordinator _pluginUi;
    private readonly MainWindowLifecycleCoordinator _lifecycle;
    private readonly DocumentOperationGate _documentOperations;
    private readonly IDocumentStateCoordinator _stateCoordinator;
    private readonly MERD.Presentation.Services.WorkspaceNavigator _navigator;
    private readonly IMerdToolPanelService _toolPanelRequests;
    private bool _syncingToolbar = true;
    private bool _colorPickersReady;
    private bool _started;
    private bool _disposed;

    public MainWindow(MainWindowDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        InitializeComponent();

        _viewModel = dependencies.ViewModel;
        _themeService = dependencies.ThemeService;
        _messages = dependencies.Messages;
        _errors = dependencies.Errors;
        _editorGateway = dependencies.EditorGateway;
        _webAssets = dependencies.WebAssets;
        _plugins = dependencies.Plugins;
        _pluginCatalog = dependencies.PluginCatalog;
        _documentOperations = dependencies.DocumentOperations;
        _stateCoordinator = dependencies.StateCoordinator;
        _navigator = dependencies.Navigator;
        _toolPanelRequests = dependencies.ToolPanels;
        _documentRecovery = new DesktopDocumentRecoveryCoordinator(
            dependencies.Session,
            _stateCoordinator,
            dependencies.Recovery,
            _messages,
            _errors,
            dependencies.DocumentOperations,
            () => _viewModel.IsBusy);
        UpdateThemeMenuHeaders();
        _editorThemeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _editorThemeTimer.Tick += OnEditorThemeTimerTick;
        _themeService.ThemeChanged += OnThemeChanged;

        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _toolPanelRequests.PanelRequested += OnToolPanelRequested;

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
            WorkspaceGrid.RowDefinitions[4],
            _errors);
        _lifecycle = new MainWindowLifecycleCoordinator(
            dependencies.Session,
            dependencies.Recovery,
            _errors,
            _stateCoordinator,
            _viewModel,
            _toolPanels.PrepareOwnerClose,
            dependencies.PluginRuntime);
        _pluginUi = new PluginUiCoordinator(
            new PluginUiHosts(
                FileMenuItem,
                EditMenuItem,
                InsertMenuItem,
                ViewMenuItem,
                PluginsMenuItem,
                ExportMenuItem,
                PanelsMenuItem,
                PluginToolbarGroups),
            _plugins,
            _errors,
            dependencies.ExportCoordinator,
            _toolPanels,
            _stateCoordinator,
            status => _viewModel.StatusText = status);
        _pluginUi.Build();
        _toolPanels.LayoutChanged += OnToolPanelLayoutChanged;
        _pluginUi.UpdatePanelMenuHeaders();

        SyncToolbarFromViewModel();
        _pluginUi.RefreshCommandStates();
        _colorPickersReady = true;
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
            _pluginUi.UpdatePanelMenuHeaders();
            _editorGateway.Attach(EditorWebView, _webAssets.GetEditorUri(CreateEditorPluginAssets(_plugins)));
            ApplyEditorTheme();
            await _documentRecovery.OfferLatestRecoveryAsync();
            await _viewModel.InitializeAsync();
            SyncToolbarFromViewModel();
            _documentRecovery.Start();
        });
    }

    private void OnClosed(object? sender, EventArgs e) => Dispose();

    private static EditorPluginAssets CreateEditorPluginAssets(IReadOnlyMerdPluginRegistry plugins)
        => new(
            plugins.DocumentBlocks
                .Select(item => item.Contribution.EditorNodeType)
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Select(type => type!)
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            plugins.InlineContents
                .Select(item => item.Contribution.EditorNodeType)
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Select(type => type!)
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            plugins.EditorExtensions.Select(item => new EditorExtensionAsset(
                item.Owner.Id,
                item.Contribution.Id,
                item.Contribution.Order,
                item.Contribution.ScriptPath,
                item.Contribution.StylePath)).ToArray(),
            plugins.DocumentBlocks.Any(item => item.Contribution.ToEditorNode is not null
                || item.Contribution.ToEditorNodeWithContext is not null)
            || plugins.InlineContents.Any(item => item.Contribution.ToEditorNode is not null
                || item.Contribution.ToEditorNodeWithContext is not null));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _documentRecovery.Dispose();
        _editorThemeTimer.Stop();
        _editorThemeTimer.Tick -= OnEditorThemeTimerTick;
        Opened -= OnOpened;
        Closed -= OnClosed;
        Dispatcher.UIThread.UnhandledException -= OnUnhandledUiException;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _toolPanelRequests.PanelRequested -= OnToolPanelRequested;
        _themeService.ThemeChanged -= OnThemeChanged;
        _toolPanels.LayoutChanged -= OnToolPanelLayoutChanged;
        _toolPanels.Dispose();
        _pluginUi.Dispose();
        _editorGateway.Dispose();
        if (_stateCoordinator is IDisposable stateCoordinatorDisposable)
        {
            stateCoordinatorDisposable.Dispose();
        }
        _navigator.Dispose();
        _pluginCatalog.Dispose();
        _documentOperations.Dispose();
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
        void Refresh()
        {
            if (updatesToolbar) SyncToolbarFromViewModel();
            _pluginUi.RefreshCommandStates();
        }

        if (Dispatcher.UIThread.CheckAccess()) Refresh();
        else Dispatcher.UIThread.Post(Refresh);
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
        => e.Handled = _lifecycle.HandleUnhandledException(e.Exception);

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_lifecycle.CloseAllowed) return;
        e.Cancel = true;
        if (await _lifecycle.PrepareCloseAsync()) Close();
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

    private void OnResetPanelLayoutClick(object? sender, RoutedEventArgs e)
        => _toolPanels.ResetLayout();

    private void OnToolPanelRequested(object? sender, MerdToolPanelRequestedEventArgs e)
    {
        void Show() => _toolPanels.Show(e.PanelId);
        if (Dispatcher.UIThread.CheckAccess()) Show();
        else Dispatcher.UIThread.Post(Show);
    }

    private void OnToolPanelLayoutChanged(object? sender, EventArgs e)
        => _pluginUi.UpdatePanelMenuHeaders();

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
        _pluginUi.ApplyTheme(palette);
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

    private async void OnOpenPluginsListClick(object? sender, RoutedEventArgs e)
    {
        var window = new PluginsWindow(_pluginCatalog, _errors, _messages);
        await window.ShowDialog(this);
    }

}
