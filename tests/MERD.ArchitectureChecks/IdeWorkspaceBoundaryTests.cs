using System.Xml.Linq;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class IdeWorkspaceBoundaryTests
{
    [Fact]
    public void DockAvaloniaIsHostOnly()
    {
        var root = FindRepositoryRoot();
        var hostProject = LoadProject(root, "src/MERD.Avalonia/MERD.Avalonia.csproj");
        Assert.Contains(
            hostProject.Descendants("PackageReference"),
            reference => reference.Attribute("Include")?.Value == "Dock.Avalonia");

        foreach (var projectPath in new[]
                 {
                     "src/MERD.Plugin.SDK/MERD.Plugin.SDK.csproj",
                     "src/MERD.Plugin.UI.Contracts/MERD.Plugin.UI.Contracts.csproj",
                     "src/MERD.ImportExport.Contracts/MERD.ImportExport.Contracts.csproj",
                     "src/MERD.Avalonia.PluginAdapters/MERD.Avalonia.PluginAdapters.csproj"
                 })
        {
            var project = LoadProject(root, projectPath);
            Assert.DoesNotContain(
                project.Descendants("PackageReference"),
                reference => reference.Attribute("Include")?.Value?.StartsWith("Dock.", StringComparison.Ordinal) == true);
        }
    }

    [Fact]
    public void MainWindowUsesTheGenericWorkspaceHostInsteadOfFourFixedHosts()
    {
        var root = FindRepositoryRoot();
        var mainWindow = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "MainWindow.axaml"));
        var mainWindowCode = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "MainWindow.axaml.cs"));
        var host = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml.cs"));
        var hostView = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml"));
        var themeResources = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "App.axaml"));

        Assert.Contains("x:Name=\"WorkspaceHostSlot\"", mainWindow, StringComparison.Ordinal);
        Assert.Contains("new DockWorkspaceHost(dependencies.WorkspaceLayoutStore)", mainWindowCode, StringComparison.Ordinal);
        Assert.Contains("WorkspaceHostSlot.Content = _workspaceHost", mainWindowCode, StringComparison.Ordinal);
        Assert.DoesNotContain("ToolPanelHost", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceGrid", mainWindow, StringComparison.Ordinal);
        Assert.Contains("IsDockingEnabled=\"True\"", hostView, StringComparison.Ordinal);
        Assert.Contains("InitializeFactory=\"True\"", hostView, StringComparison.Ordinal);
        Assert.Contains("EnableManagedWindowLayer=\"False\"", hostView, StringComparison.Ordinal);
        Assert.Contains("AutoCreateDataTemplates=\"False\"", hostView, StringComparison.Ordinal);
        Assert.Contains("WorkspaceHostToolChromeTheme", hostView, StringComparison.Ordinal);
        Assert.Contains("WorkspaceHostRootDockControlTheme", hostView, StringComparison.Ordinal);
        Assert.Contains("WorkspaceHostDockControlTheme", hostView, StringComparison.Ordinal);
        Assert.DoesNotContain("DockCommandBarHost", hostView, StringComparison.Ordinal);
        Assert.DoesNotContain("PART_ManagedWindowLayer", hostView, StringComparison.Ordinal);
        Assert.DoesNotContain("DockSelectorOverlay", hostView, StringComparison.Ordinal);
        Assert.Contains("PanelHeader", hostView, StringComparison.Ordinal);
        Assert.Contains("PanelActionButton", hostView, StringComparison.Ordinal);
        Assert.Contains("WorkspaceDockTargetLayer", hostView, StringComparison.Ordinal);
        Assert.Contains("WorkspaceHostGlobalDockTargetTheme", hostView, StringComparison.Ordinal);
        Assert.Contains("ShowDockIndicatorOnly=\"True\"", hostView, StringComparison.Ordinal);
        Assert.Contains("IndicatorDockOperation=\"Fill\"", hostView, StringComparison.Ordinal);
        Assert.DoesNotContain("PART_SelectorPanel\" IsVisible=\"True", hostView, StringComparison.Ordinal);
        Assert.Contains("DockSettings.SelectorEnabled = false", host, StringComparison.Ordinal);
        Assert.Contains("DockSettings.ShowDockablePreviewOnDrag = false", host, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"DockFontSizeNormal\">11", themeResources, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"DockToolChromeTitleMargin\">0,1,4,1", themeResources, StringComparison.Ordinal);
        Assert.Contains("DockSurface.DataTemplates.Add(new WorkspaceDockableViewTemplate())", host, StringComparison.Ordinal);
        Assert.Contains("tool.Context = panel.ViewContext", host, StringComparison.Ordinal);
        Assert.Contains("WorkspacePanelContentHost", host, StringComparison.Ordinal);
        Assert.DoesNotContain("Content = panel.Content", host, StringComparison.Ordinal);
        Assert.Contains("CreatePanel(panel)", host, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceFixedPanelChrome", host, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceDockPlacement.Center => DockOperation.Fill", host, StringComparison.Ordinal);
        Assert.Contains("HideToolsOnClose = true", host, StringComparison.Ordinal);
        Assert.Contains("CanPin = false", host, StringComparison.Ordinal);
        Assert.Contains("CanFloat = false", host, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseDockable", hostView, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceDocument", host, StringComparison.Ordinal);
        Assert.DoesNotContain("IDocumentDock", host, StringComparison.Ordinal);
        Assert.DoesNotContain("DocumentDockControl", host, StringComparison.Ordinal);
        Assert.Contains("CanDockAsDocument = false", host, StringComparison.Ordinal);
        Assert.DoesNotContain("SplitToWindow", host, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceFloatingWindowState", host, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceDockPlacement.Floating", host, StringComparison.Ordinal);
        Assert.DoesNotContain("MERD.Plugin.Dictionary", host, StringComparison.Ordinal);
        Assert.DoesNotContain("MERD.Plugin.Hyperlinks", host, StringComparison.Ordinal);
        Assert.DoesNotContain("MERD.Plugin.Navigation", host, StringComparison.Ordinal);
        Assert.DoesNotContain("MERD.Plugin.Lectern", host, StringComparison.Ordinal);
    }

    [Fact]
    public void WorkspaceAndFixedHostsShareOnePanelTabChrome()
    {
        var root = FindRepositoryRoot();
        var workspaceHost = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml"));
        var fixedHost = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Controls", "FixedPanelTabHost.axaml"));
        var panelTheme = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Styles", "WorkspacePanelChrome.axaml"));
        var colorWindow = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "UiCustomizationWindow.axaml"));
        var colorWindowCode = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "UiCustomizationWindow.axaml.cs"));
        var pluginWindow = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "PluginsWindow.axaml"));

        Assert.Contains("PanelTabChrome", workspaceHost, StringComparison.Ordinal);
        Assert.Contains("PanelTabChrome", fixedHost, StringComparison.Ordinal);
        Assert.Equal(1, Count(panelTheme, "TargetType=\"docking:PanelTabChrome\""));
        Assert.Contains("<TabStrip x:Name=\"PanelTabs\"", fixedHost, StringComparison.Ordinal);
        Assert.DoesNotContain("<TabControl", fixedHost, StringComparison.Ordinal);
        Assert.DoesNotContain("IsFocusVisible=", fixedHost, StringComparison.Ordinal);
        Assert.Contains("TargetType=\"TabStripItem\"", panelTheme, StringComparison.Ordinal);
        Assert.Contains("Content=\"Reset this color\"", colorWindow, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ResetOwnerButton\"", colorWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("PanelActionButton", colorWindowCode, StringComparison.Ordinal);
        Assert.DoesNotContain("OnTabMenuClick", colorWindowCode, StringComparison.Ordinal);
        Assert.DoesNotContain("fixed-panel-tabs", fixedHost, StringComparison.Ordinal);
        Assert.DoesNotContain("Dock.Avalonia", fixedHost, StringComparison.Ordinal);
        Assert.StartsWith("<controls:FixedPanelHostWindow", colorWindow, StringComparison.Ordinal);
        Assert.StartsWith("<controls:FixedPanelHostWindow", pluginWindow, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginDetailsHeaderAndRowsShareCompactColumnsAndCellDividers()
    {
        var root = FindRepositoryRoot();
        var view = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "PluginsWindow.axaml"));
        var rows = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "PluginsWindow.axaml.cs"));

        Assert.Contains("ColumnDefinitions=\"60,*,90,125,70\"", view, StringComparison.Ordinal);
        Assert.Contains("ColumnDefinitions.Parse(\"60,*,90,125,70\")", rows, StringComparison.Ordinal);
        Assert.Equal(5, Count(view, "Classes=\"plugin-details-cell"));
        Assert.Contains("row.Classes.Add(\"plugin-details-row\")", rows, StringComparison.Ordinal);
        Assert.Contains("cell.Classes.Add(\"plugin-details-cell\")", rows, StringComparison.Ordinal);
    }

    [Fact]
    public void FixedDialogShellOutlinesThePanelAndSeparatesItsActionFooter()
    {
        var root = FindRepositoryRoot();
        var shell = LoadProject(root, "src/MERD.Avalonia/Controls/FixedPanelWindowShell.axaml");
        var layout = Assert.Single(shell.Descendants(), element => element.Name.LocalName == "Grid");
        var panelBorder = Assert.Single(layout.Elements(), element => element.Name.LocalName == "Border");

        Assert.Equal("{DynamicResource PanelBorderBrush}", panelBorder.Attribute("BorderBrush")?.Value);
        Assert.Equal("{DynamicResource UiDialogPanelBorderThickness}", panelBorder.Attribute("BorderThickness")?.Value);
        Assert.Contains(panelBorder.Elements(), element => element.Name.LocalName == "FixedPanelTabHost");
        Assert.Contains(layout.Elements(), element => element.Name.LocalName == "PanelDivider");
        Assert.Contains(layout.Elements(), element => element.Name.LocalName == "ContentPresenter");
    }

    [Fact]
    public void WorkspaceTopologyOwnsExactlyOneBorderPerAdjacency()
    {
        var root = FindRepositoryRoot();
        var hostView = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml"));
        var boundary = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "PanelAdjacencyBoundary.cs"));

        Assert.DoesNotContain("BorderThickness=\"1,0,1,0\"", hostView, StringComparison.Ordinal);
        Assert.DoesNotContain("BorderThickness=\"0,0,0,1\"", hostView, StringComparison.Ordinal);
        Assert.Contains("PanelBorderBrush", hostView, StringComparison.Ordinal);
        Assert.Contains("new Pen(BorderBrush, LogicalBorderThickness)", boundary, StringComparison.Ordinal);
        Assert.Contains("DockResizeHitThickness", hostView, StringComparison.Ordinal);
        Assert.Contains("DockHorizontalResizeInset", hostView, StringComparison.Ordinal);
        Assert.Contains("DockVerticalResizeInset", hostView, StringComparison.Ordinal);
        Assert.Contains("pluginUi:PanelDivider", hostView, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceInsetSplitter", hostView + boundary, StringComparison.Ordinal);
    }

    [Fact]
    public void HostThemePolicyContainsNoConcretePluginKnowledge()
    {
        var root = FindRepositoryRoot();
        var service = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Services", "UiThemeService.cs"));
        var catalog = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Services", "PluginThemeCatalog.cs"));
        var hostTheme = service + catalog;

        Assert.DoesNotContain("antoniodim.merd.", hostTheme, StringComparison.Ordinal);
        Assert.DoesNotContain("Chapters and pages", hostTheme, StringComparison.Ordinal);
        Assert.DoesNotContain("Navigator text", hostTheme, StringComparison.Ordinal);
    }

    private static XDocument LoadProject(string root, string relativePath)
        => XDocument.Load(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static int Count(string source, string value)
        => source.Split(value, StringSplitOptions.None).Length - 1;

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "MERD.sln")))
            current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
