using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Docking;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Loading;
using tndrft.Extensibility.Registry;
using tndrft.UI.Contracts;
using tndrft.Plugin.UI.Contracts;
using PluginPanelInstance = tndrft.Plugin.UI.Contracts.PluginPanelInstance;

namespace tndrft.Avalonia.Views;

internal sealed record PluginUiHosts(
    MenuItem FileMenu,
    MenuItem EditMenu,
    MenuItem InsertMenu,
    MenuItem ViewMenu,
    MenuItem PluginsMenu,
    MenuItem ExportMenu,
    MenuItem PanelsMenu,
    WorkspaceToolbarPanel Toolbar);

internal sealed class PluginUiCoordinator(
    PluginUiHosts hosts,
    IReadOnlyPluginRegistry plugins,
    PluginUiContributionCatalog uiContributions,
    IErrorHandler errors,
    DesktopExportCoordinator exports,
    WorkspacePanelManager panels,
    IDocumentStateCoordinator stateCoordinator,
    Action focusEditor,
    Action<string> setStatus,
    UiThemeService themeService) : IDisposable
{
    private readonly List<(string PluginId, string SurfaceId, PluginThemeScope Scope, IPluginThemeParticipant? Participant)> _themeScopes = [];
    private readonly Dictionary<string, MenuItem> _panelMenuItems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Control>> _commandControls = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reportedCommandStateFailures = new(StringComparer.Ordinal);
    private readonly List<(string CommandId, Control Control)> _toolbarControls = [];
    private bool _disposed;

    public void Build()
    {
        RegisterPanels();
        BuildExportMenu();
        BuildContributionMenus();
        BuildContributionToolbar();
        BuildPanelsMenu();
    }

    public void RefreshCommandStates()
    {
        foreach (var (commandId, controls) in _commandControls)
        {
            var visible = false;
            var enabled = false;
            if (plugins.TryGetCommand(commandId, out var registered) && registered is not null)
            {
                try
                {
                    visible = registered.Contribution.IsVisible?.Invoke() ?? true;
                    enabled = visible && (registered.Contribution.CanExecute?.Invoke() ?? true);
                    _reportedCommandStateFailures.Remove(commandId);
                }
                catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
                {
                    if (_reportedCommandStateFailures.Add(commandId))
                    {
                        errors.Report(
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

    public void UpdatePanelMenuHeaders()
    {
        foreach (var registration in panels.Registrations.Where(
                     registration => registration.Policy.Capabilities.HasFlag(
                         WorkspacePanelCapabilities.CanHide)))
        {
            var definition = registration.Instance.Definition;
            if (_panelMenuItems.TryGetValue(definition.Id, out var item))
            {
                item.Header = panels.IsVisible(definition.Id)
                    ? $"\u2713 {definition.Title}"
                    : definition.Title;
            }
        }
    }

    public void ApplyTheme()
    {
        foreach (var item in _themeScopes)
        {
            var palette = themeService.GetResolvedPluginPalette(item.PluginId, item.SurfaceId);
            item.Scope.Apply(palette);
            item.Participant?.SetTheme(palette);
        }
    }

    private void RegisterPanels()
    {
        foreach (var registered in plugins.Panels)
        {
            PluginPanelInstance? panel = null;
            try
            {
                if (!uiContributions.TryCreatePanel(
                        registered.Owner.Id, registered.Contribution.Id, out panel)
                    || panel is null)
                {
                    throw new InvalidOperationException(
                        $"Panel '{registered.Contribution.Id}' has no UI provider from plugin '{registered.Owner.Id}'.");
                }
                var view = panel.View;
                if (view is IStateFlushParticipant flusher)
                {
                    stateCoordinator.Register(flusher.FlushStateAsync);
                }
                var scope = new PluginThemeScope(view);
                var palette = themeService.GetResolvedPluginPalette(registered.Owner.Id, registered.Contribution.Id);
                scope.Apply(palette);
                _themeScopes.Add((
                    registered.Owner.Id,
                    registered.Contribution.Id,
                    scope,
                    view as IPluginThemeParticipant));
                panels.Register(
                    registered.Contribution.Id,
                    registered.Contribution.Title,
                    scope,
                    panel,
                    ToToolPanelPlacement(registered.Contribution.DefaultPlacement),
                    registered.Contribution.DefaultSize);
                RegisterPanelActions(registered.Contribution.Id);
                panel = null;
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                panel?.Dispose();
                errors.Report(exception, $"initialize panel '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
    }

    private void RegisterPanelActions(string panelId)
    {
        foreach (var registered in plugins.PanelActions.Where(
                     action => string.Equals(action.Contribution.PanelId, panelId, StringComparison.Ordinal)))
        {
            try
            {
                var action = registered.Contribution;
                if (!plugins.TryGetCommand(action.CommandId, out var command) || command is null)
                {
                    continue;
                }
                panels.RegisterAction(
                    panelId,
                    new WorkspacePanelActionDescriptor(
                        action.Id,
                        action.Label,
                        action.CommandId,
                        action.Order,
                        action.BeginGroup,
                        () => command.Contribution.CanExecute?.Invoke() ?? true,
                        () => new ValueTask(ExecuteCommandAsync(action.CommandId))));
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                errors.Report(
                    exception,
                    $"initialize panel action '{registered.Contribution.Id}'",
                    notifyUser: false);
            }
        }
    }

    private void BuildExportMenu()
    {
        hosts.ExportMenu.Items.Clear();
        foreach (var registered in plugins.Exporters)
        {
            if (!exports.IsAvailable(registered.Contribution.Id)) continue;

            var contribution = registered.Contribution;
            var item = new MenuItem { Header = contribution.Title + "\u2026" };
            item.Click += async (_, _) => await ExportAsync(contribution);
            hosts.ExportMenu.Items.Add(item);
        }
        hosts.ExportMenu.IsEnabled = hosts.ExportMenu.Items.Count != 0;
    }

    private void BuildContributionMenus()
    {
        var menuHosts = new Dictionary<string, MenuItem>(StringComparer.OrdinalIgnoreCase)
        {
            [HostMenuSlots.File] = hosts.FileMenu,
            [HostMenuSlots.Edit] = hosts.EditMenu,
            [HostMenuSlots.Insert] = hosts.InsertMenu,
            [HostMenuSlots.View] = hosts.ViewMenu,
            [HostMenuSlots.Plugins] = hosts.PluginsMenu
        };

        hosts.InsertMenu.Items.Clear();
        foreach (var group in plugins.MenuItems.GroupBy(
                     item => item.Contribution.MenuId,
                     StringComparer.OrdinalIgnoreCase))
        {
            if (!menuHosts.TryGetValue(group.Key, out var host))
            {
                errors.Report(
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
                    item.Click += async (_, _) => await ExecuteCommandAsync(contribution.CommandId);
                    host.Items.Add(item);
                    TrackCommandControl(contribution.CommandId, item);
                }
                catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
                {
                    errors.Report(
                        exception,
                        $"initialize menu contribution '{registered.Contribution.Id}'",
                        notifyUser: false);
                }
            }
        }
    }

    private void BuildContributionToolbar()
    {
        ClearToolbarControls();
        var renderedGroups = new List<ToolbarCommandGroup>();
        foreach (var registered in plugins.ToolbarGroups
                     .OrderBy(item => item.Owner.Id, StringComparer.Ordinal)
                     .ThenBy(item => item.Contribution.Id, StringComparer.Ordinal))
        {
            try
            {
                var items = CreateToolbarGroup();
                foreach (var contribution in registered.Contribution.Buttons
                             .OrderBy(button => button.Order)
                             .ThenBy(button => button.Id, StringComparer.Ordinal))
                {
                    var button = new Button { Classes = { "toolbar" } };
                    button.Classes.Add(contribution.Layout switch
                    {
                        HostToolbarButtonLayout.Compact => "compact-command",
                        HostToolbarButtonLayout.Large => "large-command",
                        HostToolbarButtonLayout.Wide => "wide-command",
                        _ => throw new InvalidDataException(
                            $"Toolbar button '{contribution.Id}' uses an unknown layout value '{contribution.Layout}'.")
                    });
                    ToolbarCommandLayout.SetCommandLayout(button, contribution.Layout);
                    ToolTip.SetTip(button, contribution.Tooltip);
                    AutomationProperties.SetName(button, contribution.Tooltip);
                    button.Content = CreateToolbarContent(registered.Owner, contribution);
                    button.Click += async (_, _) => await ExecuteCommandAsync(contribution.CommandId);
                    items.Children.Add(button);
                    TrackCommandControl(contribution.CommandId, button);
                    _toolbarControls.Add((contribution.CommandId, button));
                }
                renderedGroups.Add(new ToolbarCommandGroup
                {
                    GroupId = registered.Contribution.Id,
                    Title = registered.Contribution.Title,
                    Child = items
                });
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                errors.Report(
                    exception,
                    $"initialize toolbar group '{registered.Contribution.Id}'",
                    notifyUser: false);
            }
        }
        hosts.Toolbar.SetPluginGroups(renderedGroups);
    }

    private void BuildPanelsMenu()
    {
        hosts.PanelsMenu.Items.Clear();
        _panelMenuItems.Clear();
        foreach (var registration in panels.Registrations.Where(
                     registration => registration.Policy.Capabilities.HasFlag(
                         WorkspacePanelCapabilities.CanHide)))
        {
            var definition = registration.Instance.Definition;
            var panelId = definition.Id;
            var item = new MenuItem { Header = definition.Title };
            item.Click += (_, _) => panels.Toggle(panelId);
            hosts.PanelsMenu.Items.Add(item);
            _panelMenuItems.Add(panelId, item);
        }
    }

    private async Task ExportAsync(HostExporterContribution contribution)
    {
        if (await exports.ExportAsync(contribution))
        {
            setStatus($"{contribution.Title} exported");
        }
    }

    private async Task ExecuteCommandAsync(string commandId)
    {
        if (!plugins.TryGetCommand(commandId, out var registered) || registered is null) return;

        try
        {
            try
            {
                await registered.Contribution.ExecuteAsync(CancellationToken.None);
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                errors.Report(
                    exception,
                    $"execute command '{commandId}' from plug-in '{registered.Owner.Id}'");
            }
            RefreshCommandStates();
        }
        finally
        {
            focusEditor();
        }
    }

    private void ClearToolbarControls()
    {
        foreach (var (commandId, control) in _toolbarControls)
        {
            if (_commandControls.TryGetValue(commandId, out var controls))
            {
                controls.Remove(control);
            }
        }
        _toolbarControls.Clear();
    }

    public void RebuildToolbar()
    {
        if (_disposed) return;
        BuildContributionToolbar();
        RefreshCommandStates();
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

    private static ToolbarCommandLayout CreateToolbarGroup()
        => new()
        { Orientation = global::Avalonia.Layout.Orientation.Horizontal };

    private object CreateToolbarContent(
        ContributionOwner owner,
        HostToolbarButtonContribution contribution)
    {
        var icon = string.IsNullOrWhiteSpace(contribution.Icon)
            ? null
            : CreateToolbarIcon(owner.Id, contribution);
        if (contribution.Layout == HostToolbarButtonLayout.Compact)
        {
            return icon is not null ? icon : new TextBlock
            {
                Text = contribution.Text ?? contribution.Tooltip,
                FontWeight = global::Avalonia.Media.FontWeight.SemiBold
            };
        }

        var label = new TextBlock
        {
            Text = contribution.Text,
            Classes = { "toolbar-command-text" },
            TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis
        };
        var content = new StackPanel
        {
            Orientation = contribution.Layout == HostToolbarButtonLayout.Large
                ? global::Avalonia.Layout.Orientation.Vertical
                : global::Avalonia.Layout.Orientation.Horizontal,
            Classes = { contribution.Layout == HostToolbarButtonLayout.Large
                ? "toolbar-large-content"
                : "toolbar-wide-content" }
        };
        if (icon is not null) content.Children.Add(icon);
        content.Children.Add(label);
        return content;
    }

    private Image CreateToolbarIcon(
        string pluginId,
        HostToolbarButtonContribution contribution)
    {
        using var stream = OpenIcon(pluginId, contribution.Icon!);
        var image = new Image { Source = new Bitmap(stream) };
        image.Classes.Add(contribution.Layout == HostToolbarButtonLayout.Large
            ? "toolbar-large-icon"
            : "toolbar-icon");
        return image;
    }

    private Stream OpenIcon(string pluginId, string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme == "avares")
        {
            return AssetLoader.Open(uri);
        }

        var package = plugins.Plugins.FirstOrDefault(item =>
            string.Equals(item.Metadata.Id, pluginId, StringComparison.Ordinal));
        if (package is null)
        {
            throw new FileNotFoundException($"The package for plug-in '{pluginId}' is unavailable.", path);
        }

        var assetPath = PluginManifest.ResolveContainedPath(package.PackagePath, path);
        if (!File.Exists(assetPath))
        {
            throw new FileNotFoundException(
                $"Plug-in asset '{path}' was not found in package '{pluginId}'.", assetPath);
        }
        return File.Open(assetPath, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static ToolPanelPlacement ToToolPanelPlacement(HostPanelPlacement placement)
        => placement switch
        {
            HostPanelPlacement.Left => ToolPanelPlacement.Left,
            HostPanelPlacement.Top => ToolPanelPlacement.Top,
            HostPanelPlacement.Right => ToolPanelPlacement.Right,
            HostPanelPlacement.Bottom => ToolPanelPlacement.Bottom,
            _ => ToolPanelPlacement.Hidden
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}
