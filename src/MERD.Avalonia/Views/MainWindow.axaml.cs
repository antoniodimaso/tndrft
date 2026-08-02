using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Docking;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Plugins;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.Infrastructure.Platform;
using MERD.Infrastructure.Storage;
using MERD.Presentation.Abstractions;
using MERD.Presentation.ViewModels;

namespace MERD.Avalonia.Views;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly MainWindowViewModel _viewModel;
    private readonly UiThemeService _themeService;
    private readonly AvaloniaDialogService _dialogs;
    private readonly ApplicationErrorHandler _errors;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly DispatcherTimer _editorThemeTimer;
    private readonly ToolPanelManager _toolPanels;
    private readonly LecternView _lecternView;
    private readonly MerdPluginRegistry _plugins;
    private readonly MerdPluginLoader _pluginLoader;
    private readonly MerdServiceProvider _pluginServices;
    private readonly DocumentSession _session;
    private readonly Dictionary<string, IDocumentExporter> _exporters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MenuItem> _panelMenuItems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Control>> _commandControls = new(StringComparer.Ordinal);
    private readonly HashSet<string> _registeredPanelIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reportedCommandStateFailures = new(StringComparer.Ordinal);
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
        _plugins = new MerdPluginRegistry();
        _pluginLoader = new MerdPluginLoader();
        RegisterPlugins(paths);
        _plugins.Seal();
        WritePluginDiagnostics();

        var mapper = new TiptapDocumentMapper(_plugins, _errors);
        _editorGateway = new NativeWebEditorGateway(_errors, mapper);
        _editorThemeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _editorThemeTimer.Tick += OnEditorThemeTimerTick;
        _themeService.ThemeChanged += OnThemeChanged;

        _session = new DocumentSession();
        IProjectRepository repository = new PluginAwareProjectRepository(new MerdPackageRepository(), _plugins, _errors);
        var clock = new SystemClock();
        var documents = new DocumentService(_session, repository, clock);
        var structure = new DocumentStructureService(_session);
        var assets = new AssetService(_session);

        _lecternView = new LecternView(_session, _dialogs, _errors);
        _pluginServices = new MerdServiceProvider();
        _pluginServices.Add<IErrorHandler>(_errors);
        _pluginServices.Add<IMessageService>(_dialogs);
        _pluginServices.Add<IFileDialogService>(_dialogs);
        _pluginServices.Add<IAppPaths>(paths);
        _pluginServices.Add<IReadOnlyMerdPluginRegistry>(_plugins);
        _pluginServices.Add(_session);
        _pluginServices.Add(documents);
        _pluginServices.Add(structure);
        _pluginServices.Add(assets);
        _pluginServices.Add<IPageEditorGateway>(_editorGateway);
        _pluginServices.Add(_lecternView);

        var conversion = new ImportExportCoordinator(
            CreateImporters(),
            CreateExporters(),
            _session);

        _viewModel = new MainWindowViewModel(
            _session,
            documents,
            structure,
            assets,
            conversion,
            _dialogs,
            _dialogs,
            _errors,
            _editorGateway);
        _pluginServices.Add(_viewModel);
        _pluginServices.Seal();

        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.ToolPanelRequested += OnToolPanelRequested;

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
        RegisterPanels();
        _toolPanels.LayoutChanged += OnToolPanelLayoutChanged;
        BuildPluginUi();
        UpdateToolPanelMenuHeaders();

        SyncToolbarFromViewModel();
        RefreshContributionStates();
        _colorPickersReady = true;
        Dispatcher.UIThread.UnhandledException += OnUnhandledUiException;
        Opened += OnOpened;
        Closed += OnClosed;
    }

    private void RegisterPlugins(IAppPaths paths)
    {
        foreach (var plugin in NativePlugins.Create())
        {
            _plugins.Register(plugin, "MERD package");
        }

        var version = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 4, 0);
        var directories = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "plugins"),
            paths.PluginsDirectory
        };
        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var error in _pluginLoader.LoadDirectory(directory, version, _plugins))
            {
                _errors.Report(error, "load a plug-in", notifyUser: false);
            }
        }

    }

    private void WritePluginDiagnostics()
    {
        try
        {
            Directory.CreateDirectory(_errors.LogsDirectory);
            File.WriteAllText(
                Path.Combine(_errors.LogsDirectory, "plugins.txt"),
                _plugins.CreateDiagnosticSnapshot());
        }
        catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
        {
            _errors.Report(exception, "write plug-in diagnostics", notifyUser: false);
        }
    }

    private IReadOnlyList<IDocumentImporter> CreateImporters()
    {
        var result = new List<IDocumentImporter>();
        foreach (var registered in _plugins.Importers)
        {
            try
            {
                result.Add(registered.Contribution.CreateImporter(_pluginServices));
            }
            catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
            {
                _errors.Report(exception, $"initialize importer '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
        return result;
    }

    private IReadOnlyList<IDocumentExporter> CreateExporters()
    {
        var result = new List<IDocumentExporter>();
        foreach (var registered in _plugins.Exporters)
        {
            try
            {
                var exporter = registered.Contribution.CreateExporter(_pluginServices);
                result.Add(exporter);
                _exporters.Add(registered.Contribution.Id, exporter);
            }
            catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
            {
                _errors.Report(exception, $"initialize exporter '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
        return result;
    }

    private void RegisterPanels()
    {
        foreach (var registered in _plugins.Panels)
        {
            try
            {
                var view = registered.Contribution.CreateView(_pluginServices) as Control
                    ?? throw new InvalidOperationException($"Panel '{registered.Contribution.Id}' did not create an Avalonia Control.");
                _toolPanels.Register(
                    registered.Contribution.Id,
                    registered.Contribution.Title,
                    view,
                    ToToolPanelPlacement(registered.Contribution.DefaultPlacement),
                    registered.Contribution.DefaultSize);
                _registeredPanelIds.Add(registered.Contribution.Id);
            }
            catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
            {
                _errors.Report(exception, $"initialize panel '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
    }

    private void BuildPluginUi()
    {
        BuildExportMenu();
        BuildContributionMenus();
        BuildContributionToolbar();
        BuildPanelsMenu();
    }

    private void BuildExportMenu()
    {
        ExportMenuItem.Items.Clear();
        foreach (var registered in _plugins.Exporters)
        {
            if (!_exporters.ContainsKey(registered.Contribution.Id))
            {
                continue;
            }

            var contribution = registered.Contribution;
            var item = new MenuItem { Header = contribution.Title + "…" };
            item.Click += async (_, _) => await ExportWithPluginAsync(contribution);
            ExportMenuItem.Items.Add(item);
        }
        ExportMenuItem.IsEnabled = ExportMenuItem.Items.Count != 0;
    }

    private void BuildContributionMenus()
    {
        var hosts = new Dictionary<string, MenuItem>(StringComparer.OrdinalIgnoreCase)
        {
            [MerdMenuSlots.File] = FileMenuItem,
            [MerdMenuSlots.Edit] = EditMenuItem,
            [MerdMenuSlots.Insert] = InsertMenuItem,
            [MerdMenuSlots.View] = ViewMenuItem
        };

        InsertMenuItem.Items.Clear();
        foreach (var group in _plugins.MenuItems.GroupBy(item => item.Contribution.MenuId, StringComparer.OrdinalIgnoreCase))
        {
            if (!hosts.TryGetValue(group.Key, out var host))
            {
                _errors.Report(
                    new InvalidDataException($"Unknown menu placement '{group.Key}'."),
                    "build plug-in menus",
                    notifyUser: false);
                continue;
            }

            foreach (var registered in group)
            {
                try
                {
                    var contribution = registered.Contribution;
                    var item = new MenuItem { Header = contribution.Label };
                    if (!string.IsNullOrWhiteSpace(contribution.Shortcut))
                    {
                        item.HotKey = KeyGesture.Parse(contribution.Shortcut);
                    }
                    if (contribution.BeginGroup && host.Items.Count > 0)
                    {
                        host.Items.Add(new Separator());
                    }
                    item.Click += async (_, _) => await ExecutePluginCommandAsync(contribution.CommandId);
                    host.Items.Add(item);
                    TrackCommandControl(contribution.CommandId, item);
                }
                catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
                {
                    _errors.Report(
                        exception,
                        $"initialize menu contribution '{registered.Contribution.Id}'",
                        notifyUser: false);
                }
            }
        }
    }

    private void BuildContributionToolbar()
    {
        PluginToolbarGroups.Children.Clear();
        foreach (var group in _plugins.ToolbarItems.GroupBy(item => item.Contribution.GroupId, StringComparer.Ordinal))
        {
            var items = CreateToolbarGroup();
            foreach (var registered in group)
            {
                try
                {
                    var contribution = registered.Contribution;
                    if (contribution.BeginGroup && items.Children.Count != 0)
                    {
                        AddToolbarGroup(items);
                        items = CreateToolbarGroup();
                    }

                    var button = new Button { Classes = { "toolbar" } };
                    ToolTip.SetTip(button, contribution.Tooltip);
                    AutomationProperties.SetName(button, contribution.Tooltip);
                    button.Content = CreateToolbarContent(contribution);
                    button.Click += async (_, _) => await ExecutePluginCommandAsync(contribution.CommandId);
                    items.Children.Add(button);
                    TrackCommandControl(contribution.CommandId, button);
                }
                catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
                {
                    _errors.Report(
                        exception,
                        $"initialize toolbar contribution '{registered.Contribution.Id}'",
                        notifyUser: false);
                }
            }
            AddToolbarGroup(items);
        }
    }

    private static StackPanel CreateToolbarGroup()
        => new()
        {
            Orientation = global::Avalonia.Layout.Orientation.Horizontal,
            Spacing = 2
        };

    private void AddToolbarGroup(StackPanel items)
    {
        if (items.Children.Count == 0)
        {
            return;
        }

        PluginToolbarGroups.Children.Add(new Border
        {
            Classes = { "toolbar-group" },
            BorderThickness = new Thickness(0),
            Child = items
        });
    }

    private void BuildPanelsMenu()
    {
        PanelsMenuItem.Items.Clear();
        foreach (var registered in _plugins.Panels)
        {
            var panelId = registered.Contribution.Id;
            if (!_registeredPanelIds.Contains(panelId))
            {
                continue;
            }
            var item = new MenuItem();
            item.Click += (_, _) => _toolPanels.Toggle(panelId);
            PanelsMenuItem.Items.Add(item);
            _panelMenuItems.Add(panelId, item);
        }
    }

    private static object CreateToolbarContent(MerdToolbarItemContribution contribution)
    {
        if (!string.IsNullOrWhiteSpace(contribution.Icon))
        {
            using var stream = OpenIcon(contribution.Icon);
            return new Image
            {
                Classes = { "toolbar-icon" },
                Source = new Bitmap(stream)
            };
        }

        return new TextBlock
        {
            Text = contribution.Text ?? contribution.Tooltip,
            FontWeight = global::Avalonia.Media.FontWeight.SemiBold
        };
    }

    private static Stream OpenIcon(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme == "avares")
        {
            return AssetLoader.Open(uri);
        }

        var fullPath = Path.GetFullPath(path);
        return File.OpenRead(fullPath);
    }

    private async Task ExportWithPluginAsync(MerdExporterContribution contribution)
    {
        if (!_exporters.TryGetValue(contribution.Id, out var exporter))
        {
            return;
        }

        await _errors.RunAsync($"export with '{contribution.Id}'", async () =>
        {
            await _editorGateway.FlushAsync();
            var extensions = exporter.SupportedExtensions
                .Where(extension => !string.IsNullOrWhiteSpace(extension))
                .Select(extension => extension.StartsWith('.') ? extension : $".{extension}")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var defaultExtension = contribution.DefaultExtension.StartsWith('.')
                ? contribution.DefaultExtension
                : $".{contribution.DefaultExtension}";
            var suggestedName = SanitizeFileName(_session.Project.Document.Title) + defaultExtension;
            var path = await _dialogs.SaveFileAsync(
                $"Export {contribution.Title}",
                suggestedName,
                defaultExtension,
                [new FileDialogFilter(contribution.Title, extensions)]);
            if (path is null)
            {
                return;
            }

            await exporter.ExportAsync(_session.Project, path);
            _viewModel.StatusText = $"{contribution.Title} exported";
        });
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var result = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(result) ? "Untitled" : result;
    }

    private void TrackCommandControl(string commandId, Control control)
    {
        if (!_commandControls.TryGetValue(commandId, out var controls))
        {
            controls = [];
            _commandControls.Add(commandId, controls);
        }
        controls.Add(control);
    }

    private async Task ExecutePluginCommandAsync(string commandId)
    {
        if (!_plugins.TryGetCommand(commandId, out var registered) || registered is null)
        {
            return;
        }

        await _errors.RunAsync(
            $"execute command '{commandId}' from plug-in '{registered.Owner.Id}'",
            () => registered.Contribution.ExecuteAsync(_pluginServices, CancellationToken.None).AsTask());
        RefreshContributionStates();
    }

    private void RefreshContributionStates()
    {
        foreach (var (commandId, controls) in _commandControls)
        {
            var visible = false;
            var enabled = false;
            if (_plugins.TryGetCommand(commandId, out var registered) && registered is not null)
            {
                try
                {
                    visible = registered.Contribution.IsVisible?.Invoke(_pluginServices) ?? true;
                    enabled = visible && (registered.Contribution.CanExecute?.Invoke(_pluginServices) ?? true);
                    _reportedCommandStateFailures.Remove(commandId);
                }
                catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
                {
                    if (_reportedCommandStateFailures.Add(commandId))
                    {
                        _errors.Report(
                            exception,
                            $"evaluate command state '{commandId}' from plug-in '{registered.Owner.Id}'",
                            notifyUser: false);
                    }
                }
            }

            foreach (var control in controls)
            {
                control.IsVisible = visible;
                control.IsEnabled = enabled;
            }
        }
    }

    private static ToolPanelPlacement ToToolPanelPlacement(MerdPanelPlacement placement)
        => placement switch
        {
            MerdPanelPlacement.Left => ToolPanelPlacement.Left,
            MerdPanelPlacement.Top => ToolPanelPlacement.Top,
            MerdPanelPlacement.Right => ToolPanelPlacement.Right,
            MerdPanelPlacement.Bottom => ToolPanelPlacement.Bottom,
            MerdPanelPlacement.Floating => ToolPanelPlacement.Floating,
            _ => ToolPanelPlacement.Hidden
        };

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (_started) return;
        _started = true;
        await _errors.RunAsync("start MERD", async () =>
        {
            _toolPanels.Initialize();
            UpdateToolPanelMenuHeaders();
            _editorGateway.Attach(EditorWebView, EditorAssetLocator.GetEditorUri(_plugins));
            ApplyEditorTheme();
            await _viewModel.InitializeAsync();
            SyncToolbarFromViewModel();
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
        _pluginLoader.Dispose();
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
            RefreshContributionStates();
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
            if (!await _viewModel.ConfirmPendingChangesAsync())
            {
                return;
            }

            _toolPanels.PrepareOwnerClose();
            _allowClose = true;
            Close();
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
        foreach (var registered in _plugins.Panels)
        {
            if (_panelMenuItems.TryGetValue(registered.Contribution.Id, out var item))
            {
                item.Header = _toolPanels.IsVisible(registered.Contribution.Id)
                    ? $"✓ {registered.Contribution.Title}"
                    : registered.Contribution.Title;
            }
        }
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
