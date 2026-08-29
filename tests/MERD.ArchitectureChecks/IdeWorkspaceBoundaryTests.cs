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

        Assert.Contains("DockWorkspaceHost", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("ToolPanelHost", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceGrid", mainWindow, StringComparison.Ordinal);
        Assert.Contains("IsDockingEnabled=\"True\"", File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml")), StringComparison.Ordinal);
        Assert.Contains("InitializeFactory=\"True\"", File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml")), StringComparison.Ordinal);
        Assert.Contains("EnableManagedWindowLayer=\"False\"", File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml")), StringComparison.Ordinal);
        Assert.Contains("DataType=\"dockModels:Document\"", File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml")), StringComparison.Ordinal);
        Assert.Contains("DataType=\"dockModels:Tool\"", File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Docking", "DockWorkspaceHost.axaml")), StringComparison.Ordinal);
        Assert.Contains("new Func<IServiceProvider, object>(_ => panel.Content)", host, StringComparison.Ordinal);
        Assert.Contains("documentContent.Content = contentFactory", host, StringComparison.Ordinal);
        Assert.Contains("toolContent.Content = contentFactory", host, StringComparison.Ordinal);
        Assert.Contains("application.DataTemplates.Add(new WorkspaceDockableViewTemplate())", host, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceDockPlacement.Center => DockOperation.Fill", host, StringComparison.Ordinal);
        Assert.Contains("HideToolsOnClose = true", host, StringComparison.Ordinal);
        Assert.Contains("HideDocumentsOnClose = true", host, StringComparison.Ordinal);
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
