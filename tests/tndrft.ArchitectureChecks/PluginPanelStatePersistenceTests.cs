using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class PluginPanelStatePersistenceTests
{
    [Fact]
    public void NavigationPersistsExpansionThroughItsOwnPluginSettings()
    {
        var root = FindRepositoryRoot();
        var navigation = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugins", "tndrft.Plugin.Navigation", "NavigationPanel.cs"));

        Assert.Contains("_context.Settings.GetAsync", navigation, StringComparison.Ordinal);
        Assert.Contains("_context.Settings.SetAsync", navigation, StringComparison.Ordinal);
        Assert.Contains("snapshot.DocumentId", navigation, StringComparison.Ordinal);
    }

    [Fact]
    public void DictionaryPersistsCollapsedGroupsThroughItsOwnPluginSettings()
    {
        var root = FindRepositoryRoot();
        var dictionary = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Plugins", "tndrft.Plugin.Dictionary", "DictionaryPanel.cs"));

        Assert.Contains("_context.Settings.GetAsync", dictionary, StringComparison.Ordinal);
        Assert.Contains("_context.Settings.SetAsync", dictionary, StringComparison.Ordinal);
        Assert.Contains("CollapsedGroupsSettingKey", dictionary, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "tndrft.sln")))
            current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
