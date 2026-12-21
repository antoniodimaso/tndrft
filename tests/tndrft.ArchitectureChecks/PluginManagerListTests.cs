using tndrft.Avalonia.Views;
using tndrft.Extensibility.Contracts;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class PluginManagerListTests
{
    [Fact]
    public void SearchMatchesNameOrIdWithoutChangingCatalogEntries()
    {
        var code = Entry("example.code", "Code tools");
        var math = Entry("example.math", "Equations");
        var entries = new[] { code, math };

        Assert.Equal([code], PluginsWindow.FilterEntries(entries, " CODE ").ToArray());
        Assert.Equal([math], PluginsWindow.FilterEntries(entries, "EXAMPLE.MATH").ToArray());
        Assert.Equal(entries, PluginsWindow.FilterEntries(entries, string.Empty).ToArray());
        Assert.Equal(2, entries.Length);
    }

    private static PluginCatalogEntry Entry(string id, string name)
        => new(new PluginMetadata(id, name, "tests", new Version(1, 0)),
            PluginOrigin.Native, PluginState.Active, true, true, [], "package");
}
