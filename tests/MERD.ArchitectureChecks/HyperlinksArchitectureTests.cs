using System.Text.Json;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class HyperlinksArchitectureTests
{
    [Fact]
    public void HyperlinksPackageDependsOnlyOnPublicContractsAndOwnsItsEditorAssets()
    {
        var root = FindRepositoryRoot();
        var packageRoot = Path.Combine(root, "src", "MERD.Plugins", "MERD.Plugin.Hyperlinks");
        var project = File.ReadAllText(Path.Combine(packageRoot, "MERD.Plugin.Hyperlinks.csproj"));

        Assert.Contains("MERD.Plugin.SDK", project, StringComparison.Ordinal);
        Assert.Contains("MERD.Plugin.UI.Contracts", project, StringComparison.Ordinal);
        Assert.Contains("MERD.ImportExport.Contracts", project, StringComparison.Ordinal);
        Assert.Contains("Avalonia", project, StringComparison.Ordinal);
        Assert.DoesNotContain("MERD.Domain", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MERD.Application", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MERD.Avalonia", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MERD.Extensibility", project, StringComparison.OrdinalIgnoreCase);

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(packageRoot, "plugin.json")));
        Assert.Equal("antoniodim.merd.hyperlinks", manifest.RootElement.GetProperty("id").GetString());
        Assert.Equal("MERD.Plugin.Hyperlinks.dll",
            manifest.RootElement.GetProperty("entryPoint").GetProperty("assembly").GetString());
        Assert.Contains(
            "document-content",
            manifest.RootElement.GetProperty("capabilities").EnumerateArray().Select(value => value.GetString()),
            StringComparer.Ordinal);
        var extension = Assert.Single(manifest.RootElement.GetProperty("editorExtensions").EnumerateArray());
        Assert.True(File.Exists(Path.Combine(packageRoot, "bundle", extension.GetProperty("script").GetString()!)));
        Assert.True(File.Exists(Path.Combine(packageRoot, "bundle", extension.GetProperty("style").GetString()!)));

        var packaging = File.ReadAllText(Path.Combine(root, "scripts", "package-native-plugins.mjs"));
        Assert.Contains("manifestPath", packaging, StringComparison.Ordinal);
        Assert.Contains("const editorPath = join(bundlePath, 'editor')", packaging, StringComparison.Ordinal);
        Assert.Contains("join(destination, 'editor')", packaging, StringComparison.Ordinal);
        Assert.DoesNotContain("MERD.Plugin.Hyperlinks", packaging, StringComparison.Ordinal);
        Assert.DoesNotContain("antoniodim.merd.hyperlinks", packaging, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "MERD.sln")))
            current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
