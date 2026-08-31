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
        var host = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml.cs"));
        var hostView = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml"));
        var themeResources = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "App.axaml"));

        Assert.Contains("DockWorkspaceHost", mainWindow, StringComparison.Ordinal);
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
        Assert.Contains("WorkspacePanelHeader", hostView, StringComparison.Ordinal);
        Assert.Contains("WorkspacePanelActionButton", hostView, StringComparison.Ordinal);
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

    private static XDocument LoadProject(string root, string relativePath)
        => XDocument.Load(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "MERD.sln")))
            current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
