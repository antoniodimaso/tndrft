using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact]
    public void EditorFocusIsRestoredAcrossNativeAndDocumentLayers()
    {
        var root = FindRepositoryRoot();
        var commands = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Editor", "EditorCommandCoordinator.cs"));
        var pluginUi = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Views", "PluginUiCoordinator.cs"));

        Xunit.Assert.Contains("lifecycle.WebView?.Focus()", commands, StringComparison.Ordinal);
        Xunit.Assert.Contains("EditorMessageTypes.Focus", commands, StringComparison.Ordinal);
        Xunit.Assert.Contains("finally", pluginUi, StringComparison.Ordinal);
        Xunit.Assert.Contains("focusEditor();", pluginUi, StringComparison.Ordinal);
    }
}
