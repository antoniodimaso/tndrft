using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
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
    private readonly IErrorHandler _errors;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly IEmbeddedWebAssetProvider _webAssets;
    private readonly DesktopDocumentRecoveryCoordinator _documentRecovery;
    private readonly WorkspacePanelManager _toolPanels;
    private readonly ToolbarLayoutCoordinator _toolbarLayout;
    private readonly IReadOnlyPluginRegistry _plugins;
    private readonly PluginUiCoordinator _pluginUi;
    private readonly MainWindowLifecycleCoordinator _lifecycle;
    private readonly MainWindowBindingCoordinator _bindings;
    private readonly MainWindowThemeCoordinator _themeCoordinator;
    private readonly MainWindowCommandCoordinator _commandCoordinator;
    private readonly DocumentOperationGate _documentOperations;
    private readonly IDocumentStateCoordinator _stateCoordinator;
    private readonly MERD.Presentation.Services.WorkspaceNavigator _navigator;
    private readonly PageTabController _pageTabs;
    private readonly DockWorkspaceHost _workspaceHost;
    private readonly DocumentSession _session;
    private bool _started;
    private bool _disposed;

    public MainWindow(MainWindowDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        InitializeComponent();

        _viewModel = dependencies.ViewModel;
        _errors = dependencies.Errors;
        _editorGateway = dependencies.EditorGateway;
        _webAssets = dependencies.WebAssets;
        _plugins = dependencies.Plugins;
        _documentOperations = dependencies.DocumentOperations;
        _session = dependencies.Session;
        _stateCoordinator = dependencies.StateCoordinator;
        _navigator = dependencies.Navigator;
        _workspaceHost = new DockWorkspaceHost(dependencies.WorkspaceLayoutStore);
        WorkspaceHostSlot.Content = _workspaceHost;
        _documentRecovery = new DesktopDocumentRecoveryCoordinator(
            dependencies.Session,
            _stateCoordinator,
            dependencies.Recovery,
            dependencies.Messages,
            _errors,
            dependencies.DocumentOperations,
            () => _viewModel.IsBusy);
        DataContext = _viewModel;
        ToolbarPanel.DataContext = _viewModel;
        ToolbarPanel.InitializeCoreGroups(
            InitialToolbarGroups.Children.OfType<ToolbarCommandGroup>().ToArray());
        EditorSurface.DataContext = _viewModel;
        _pageTabs = new PageTabController(
            dependencies.Session, _navigator, PageTabs, _errors, dependencies.WorkspacePageTabsStore);

        (ToolbarPanel.Parent as Panel)?.Children.Remove(ToolbarPanel);
        (EditorSurface.Parent as Panel)?.Children.Remove(EditorSurface);
        _toolPanels = new WorkspacePanelManager(_workspaceHost, _errors);
        _toolPanels.Register(
            "merd.core.toolbar",
            "Toolbar",
            ToolbarPanel,
            new EmptyPanelLifetime(),
            ToolPanelPlacement.Top,
            110,
            WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.CanCollapseContent
                | WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.IsWorkspaceEdgeBand,
            proportion: 0.08);
        _toolbarLayout = new ToolbarLayoutCoordinator(
            ToolbarPanel,
            dependencies.ToolbarLayoutStore,
            dependencies.PluginCatalog,
            dependencies.Messages,
            _errors);
        _toolPanels.RegisterAction(
            "merd.core.toolbar",
            new WorkspacePanelActionDescriptor(
                "merd.core.toolbar.reset-layout",
                "Reset Toolbar",
                "merd.core.toolbar.reset-layout",
                ExecuteAsync: _toolbarLayout.ResetAsync));
        _toolPanels.Register(
            "merd.core.editor",
            "Editor",
            EditorSurface,
            new EmptyPanelLifetime(),
            ToolPanelPlacement.Center,
            160,
            WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.CanJoinTabGroup);
        _lifecycle = new MainWindowLifecycleCoordinator(
            _errors,
            new EmergencyRecoveryWriter(
                dependencies.Session,
                dependencies.Recovery,
                _editorGateway,
                _errors),
            _viewModel,
            async cancellationToken =>
            {
                await _pageTabs.FlushAsync(cancellationToken).ConfigureAwait(true);
                await _toolbarLayout.FlushAsync(cancellationToken).ConfigureAwait(true);
                await _toolPanels.PrepareOwnerCloseAsync(cancellationToken).ConfigureAwait(true);
            },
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
                ToolbarPanel),
            _plugins,
            dependencies.UiContributions,
            _errors,
            dependencies.ExportCoordinator,
            _toolPanels,
            _stateCoordinator,
            _editorGateway.Focus,
            status => _viewModel.StatusText = status,
            dependencies.ThemeService);
        _pluginUi.Build();
        _pluginUi.UpdatePanelMenuHeaders();

        _themeCoordinator = new MainWindowThemeCoordinator(
            this,
            dependencies.ThemeService,
            _editorGateway,
            _pluginUi,
            _errors,
            dependencies.ProductIdentity,
            ModernThemeMenuItem,
            BlueThemeMenuItem,
            CustomizedThemeMenuItem);
        _themeCoordinator.Initialize();
        _commandCoordinator = new MainWindowCommandCoordinator(
            this,
            _toolPanels,
            _pluginUi,
            dependencies.ToolPanels,
            dependencies.PluginCatalog,
            _errors,
            dependencies.Messages);

        _bindings = new MainWindowBindingCoordinator(
            _viewModel,
            ParagraphRoleBox,
            FontFamilyBox,
            FontSizeBox,
            TextColorPicker,
            TextColorSwatch,
            HighlightColorPicker,
            HighlightColorSwatch,
            ZoomBox,
            _pluginUi.RefreshCommandStates);
        _bindings.Initialize();
        _pluginUi.RefreshCommandStates();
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
            await _toolbarLayout.InitializeAsync().ConfigureAwait(true);
            await _toolPanels.InitializeAsync().ConfigureAwait(true);
            await _pageTabs.InitializeAsync().ConfigureAwait(true);
            _pluginUi.UpdatePanelMenuHeaders();
            var editorUri = await _webAssets.GetEditorUriAsync(
                CreateEditorPluginAssets(_plugins), cancellationToken: default);
            _editorGateway.Attach(EditorWebView, editorUri);
            _themeCoordinator.ApplyEditorTheme();
            await _documentRecovery.OfferLatestRecoveryAsync();
            await _viewModel.InitializeAsync();
            SyncToolbarFromViewModel();
            _documentRecovery.Start();
        });
    }

    private void OnClosed(object? sender, EventArgs e) => Dispose();

    private static EditorPluginAssets CreateEditorPluginAssets(IReadOnlyPluginRegistry plugins)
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
        _themeCoordinator.Dispose();
        _commandCoordinator.Dispose();
        _viewModel.Dispose();
        Opened -= OnOpened;
        Closed -= OnClosed;
        Dispatcher.UIThread.UnhandledException -= OnUnhandledUiException;
        _bindings.Dispose();
        _pageTabs.Dispose();
        _toolbarLayout.Dispose();
        _toolPanels.Dispose();
        _pluginUi.Dispose();
        ToolbarPanel.Dispose();
        _editorGateway.Dispose();
        if (_stateCoordinator is IDisposable stateCoordinatorDisposable)
        {
            stateCoordinatorDisposable.Dispose();
        }
        _navigator.Dispose();
        _documentOperations.Dispose();
        _session.Dispose();
        GC.SuppressFinalize(this);
    }


    private void SyncToolbarFromViewModel() => _bindings.SyncToolbarFromViewModel();

    private async void OnUnhandledUiException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (!await _lifecycle.HandleUnhandledExceptionAsync(e.Exception).ConfigureAwait(true)
            && global::Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown(1);
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_lifecycle.CloseAllowed) return;
        e.Cancel = true;
        if (await _lifecycle.PrepareCloseAsync()) Close();
    }

    private void OnParagraphRoleChanged(object? sender, SelectionChangedEventArgs e)
        => _bindings.HandleParagraphRoleChanged(sender, e);

    private void OnFontFamilyChanged(object? sender, SelectionChangedEventArgs e)
        => _bindings.HandleFontFamilyChanged(sender, e);

    private void OnFontFamilyLostFocus(object? sender, RoutedEventArgs e)
        => _bindings.CommitFontFamilyText();

    private void OnFontSizeChanged(object? sender, SelectionChangedEventArgs e)
        => _bindings.HandleFontSizeChanged(sender, e);

    private void OnFontSizeLostFocus(object? sender, RoutedEventArgs e)
        => _bindings.CommitFontSizeText();

    private void OnTextColorChanged(object? sender, ColorChangedEventArgs e)
        => _bindings.HandleTextColorChanged(sender, e);

    private void OnHighlightColorChanged(object? sender, ColorChangedEventArgs e)
        => _bindings.HandleHighlightColorChanged(sender, e);


    private void OnClearHighlightClick(object? sender, RoutedEventArgs e)
        => _bindings.ClearHighlight();

    private void OnZoomSelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
        => _bindings.HandleZoomSelectionChanged(sender, e);

    private void OnZoom100Click(object? sender, RoutedEventArgs e) => _viewModel.SetZoom(100);

    private async void OnWorkspaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control) return;
        if (e.Key == Key.Tab)
        {
            await _pageTabs.ActivateRelativeAsync(
                (e.KeyModifiers & KeyModifiers.Shift) != 0 ? -1 : 1);
            e.Handled = true;
        }
        else if (e.Key == Key.W)
        {
            await _pageTabs.CloseActiveAsync();
            e.Handled = true;
        }
    }

    private void OnResetPanelLayoutClick(object? sender, RoutedEventArgs e)
        => _commandCoordinator.ResetPanelLayout();

    private async void OnModernThemeClick(object? sender, RoutedEventArgs e)
        => await _themeCoordinator.HandleModernThemeClickAsync(sender, e);

    private async void OnBlueThemeClick(object? sender, RoutedEventArgs e)
        => await _themeCoordinator.HandleBlueThemeClickAsync(sender, e);

    private async void OnCustomizedThemeClick(object? sender, RoutedEventArgs e)
        => await _themeCoordinator.HandleCustomizedThemeClickAsync(sender, e);

    private async void OnCustomizeColorsClick(object? sender, RoutedEventArgs e)
        => await _themeCoordinator.HandleCustomizeColorsClickAsync(sender, e);

    private void UpdateThemeMenuHeaders()
        => _themeCoordinator.UpdateThemeMenuHeaders();

    private void OnExitClick(object? sender, RoutedEventArgs e) => _commandCoordinator.Exit();

    private async void OnOpenPluginsListClick(object? sender, RoutedEventArgs e)
        => await _commandCoordinator.OpenPluginsListAsync();

}
