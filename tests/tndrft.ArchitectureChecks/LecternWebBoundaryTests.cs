using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class LecternWebBoundaryTests
{
    [Fact]
    public void LecternWebSourceDoesNotLiveInTheCoreEditorProject()
    {
        var root = FindRepositoryRoot();
        var editorSource = Path.Combine(root, "src", "tndrft.Editor.Tiptap", "src");
        var editorBuild = File.ReadAllText(Path.Combine(root, "src", "tndrft.Editor.Tiptap", "build.mjs"));
        var editorPackage = File.ReadAllText(Path.Combine(root, "src", "tndrft.Editor.Tiptap", "package.json"));
        var avaloniaProject = File.ReadAllText(Path.Combine(root, "src", "tndrft.Avalonia", "tndrft.Avalonia.csproj"));

        Assert.Empty(Directory.EnumerateFiles(editorSource, "*lectern*", SearchOption.AllDirectories));
        Assert.DoesNotContain("lectern", editorBuild, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pdfjs-dist", editorPackage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lectern", avaloniaProject, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LecternOwnsItsWebBuildAndPackageDependencies()
    {
        var root = FindRepositoryRoot();
        var webRoot = Path.Combine(root, "src", "tndrft.Plugins", "tndrft.Plugin.Lectern", "web");
        var package = File.ReadAllText(Path.Combine(webRoot, "package.json"));
        var build = File.ReadAllText(Path.Combine(webRoot, "build.mjs"));

        Assert.Contains("pdfjs-dist", package, StringComparison.Ordinal);
        Assert.Contains("lectern.ts", build, StringComparison.Ordinal);
        Assert.Contains("bundle", build, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(webRoot, "package-lock.json")));
        Assert.True(File.Exists(Path.Combine(webRoot, "src", "lectern.ts")));
        Assert.True(File.Exists(Path.Combine(webRoot, "src", "lectern.html")));
        Assert.True(File.Exists(Path.Combine(webRoot, "src", "lectern.css")));
    }

    [Fact]
    public void LecternCleanupIsExplicitTestedAndDoesNotSwallowFailures()
    {
        var root = FindRepositoryRoot();
        var webRoot = Path.Combine(root, "src", "tndrft.Plugins", "tndrft.Plugin.Lectern", "web");
        var lectern = File.ReadAllText(Path.Combine(webRoot, "src", "lectern.ts"));
        var cleanup = File.ReadAllText(Path.Combine(webRoot, "src", "document-cleanup.ts"));
        var package = File.ReadAllText(Path.Combine(webRoot, "package.json"));

        Assert.Contains("runDocumentCleanup", lectern, StringComparison.Ordinal);
        Assert.Contains("combineOperationAndCleanupFailure", lectern, StringComparison.Ordinal);
        Assert.Contains("AggregateError", cleanup, StringComparison.Ordinal);
        Assert.DoesNotContain("catch {", lectern, StringComparison.Ordinal);
        Assert.Contains("document-cleanup.test.ts", package, StringComparison.Ordinal);
    }

    [Fact]
    public void NativePluginWebBuildDiscoveryIsGeneric()
    {
        var root = FindRepositoryRoot();
        var script = File.ReadAllText(Path.Combine(root, "scripts", "build-native-plugin-web.mjs"));

        Assert.Contains("src', 'tndrft.Plugins", script, StringComparison.Ordinal);
        Assert.Contains("package.json", script, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.Plugin.Lectern", script, StringComparison.Ordinal);
        Assert.DoesNotContain("antoniodim.tndrft.lectern", script, StringComparison.Ordinal);
    }

    [Fact]
    public void NativePanelLifecycleUsesPublicUiContractsWithoutConcreteHostCoupling()
    {
        var root = FindRepositoryRoot();
        var contracts = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugin.UI.Contracts", "PluginUiContributions.cs"));
        var sdk = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugin.SDK", "PluginContributions.cs"));
        var workspaceHost = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Avalonia", "Docking", "DockWorkspaceHost.axaml.cs"));
        var lectern = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugins", "tndrft.Plugin.Lectern", "LecternPanel.cs"));
        var navigation = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugins", "tndrft.Plugin.Navigation", "NavigationPanel.cs"));

        Assert.DoesNotContain("IPluginPanelHeaderActionProvider", contracts, StringComparison.Ordinal);
        Assert.Contains("IPluginPanelReparentingAware", contracts, StringComparison.Ordinal);
        Assert.Contains("IPluginPanelVisibilityAware", contracts, StringComparison.Ordinal);
        Assert.Contains("IPluginPanelReparentingAware", workspaceHost, StringComparison.Ordinal);
        Assert.Contains("IPluginPanelVisibilityAware", workspaceHost, StringComparison.Ordinal);
        Assert.Contains("BeginReparenting", workspaceHost, StringComparison.Ordinal);
        Assert.Contains("NotifyPanelHiding", workspaceHost, StringComparison.Ordinal);
        Assert.DoesNotContain("IPluginPanelHeaderActionProvider", lectern, StringComparison.Ordinal);
        Assert.DoesNotContain("IPluginPanelHeaderActionProvider", navigation, StringComparison.Ordinal);
        Assert.Contains("AddPanelAction", sdk, StringComparison.Ordinal);
        Assert.Contains("_viewer.BeginReparenting(true)", lectern, StringComparison.Ordinal);
        Assert.Contains("RestartViewerNavigation", lectern, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.Plugin.Lectern", workspaceHost, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.Plugin.Navigation", workspaceHost, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.UI.Contracts", lectern, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentReplacementRefreshesPluginContextsAndLecternState()
    {
        var root = FindRepositoryRoot();
        var contextFactory = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Avalonia", "Composition", "PluginCapabilityFactory.cs"));
        var lectern = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugins", "tndrft.Plugin.Lectern", "LecternPanel.cs"));

        Assert.Contains("_session.ProjectChanged += OnProjectChanged", contextFactory, StringComparison.Ordinal);
        Assert.Contains("AffectsEntireDocument: true", contextFactory, StringComparison.Ordinal);
        Assert.Contains("_context.Documents.Changed += OnDocumentChanged", lectern, StringComparison.Ordinal);
        Assert.Contains("e.Changes.AffectsEntireDocument", lectern, StringComparison.Ordinal);
    }

    [Fact]
    public void LecternPersistsValidatedViewerPositionMessages()
    {
        var root = FindRepositoryRoot();
        var lectern = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugins", "tndrft.Plugin.Lectern", "LecternPanel.cs"));

        Assert.Contains("_viewer.WebMessageReceived += OnWebMessageReceived", lectern, StringComparison.Ordinal);
        Assert.Contains("message.LoadId, _activeLoadId", lectern, StringComparison.Ordinal);
        Assert.Contains("new UpsertPluginStateRequest", lectern, StringComparison.Ordinal);
        Assert.Contains("await _stateCaptureTask", lectern, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "tndrft.sln")))
            current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
