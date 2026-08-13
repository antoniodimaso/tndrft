using System.Xml.Linq;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class MerdArchitectureTests
{
    private static readonly string[] RemovedCompatibilitySymbols =
    [
        "MERD.Plugin.Contracts",
        "MerdServiceProvider",
        "MerdArchiveMigrator",
        "LegacyContentJsonConverter",
        "LegacyDictionaryContentMigrator",
        "MerdDocumentMigrator",
        "CheckLegacyArchiveRejection",
        "LegacyArchivesAreRejected"
    ];

    private static readonly string[] PluginIconNames =
    [
        "canvas.png",
        "dictionary.png",
        "insert-image.png",
        "math-formula.png",
        "math-function.png"
    ];

    [Fact]
    public void RemovedCompatibilityInfrastructureDoesNotReturn()
    {
        var root = FindRepositoryRoot();
        var sourceFiles = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path => path.Contains("\\src\\", StringComparison.OrdinalIgnoreCase)
                || path.Contains("/src/", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("\\node_modules\\", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("\\dist\\", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith("RepositoryCleanupGuardrailTests.cs", StringComparison.OrdinalIgnoreCase))
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

        foreach (var path in sourceFiles)
        {
            var content = File.ReadAllText(path);
            foreach (var symbol in RemovedCompatibilitySymbols)
            {
                Xunit.Assert.DoesNotContain(symbol, content, StringComparison.Ordinal);
            }
        }

        Xunit.Assert.False(Directory.Exists(Path.Combine(root, "tools", "MERD.Migrator")));
    }

    [Fact]
    public void PluginIconsAreOwnedByTheirPackages()
    {
        var root = FindRepositoryRoot();
        foreach (var icon in PluginIconNames)
        {
            var hostPath = Path.Combine(root, "src", "MERD.Avalonia", "Assets", "Icons", icon);
            Xunit.Assert.False(File.Exists(hostPath), $"Host still contains the plug-in-owned icon: {icon}");

            var pluginPath = Directory.EnumerateFiles(
                    Path.Combine(root, "src", "MERD.Plugins"),
                    icon,
                    SearchOption.AllDirectories)
                .FirstOrDefault();
            Xunit.Assert.NotNull(pluginPath);
        }

        var packaging = File.ReadAllText(Path.Combine(root, "scripts", "package-native-plugins.mjs"));
        Xunit.Assert.Contains("iconDirectory", packaging, StringComparison.Ordinal);
        Xunit.Assert.Contains("join(destination, 'Assets')", packaging, StringComparison.Ordinal);
    }

    [Fact]
    public void SolutionProjectsAndProjectReferencesRemainConsistent()
    {
        var root = FindRepositoryRoot();
        var solution = File.ReadAllText(Path.Combine(root, "MERD.sln"));
        var projects = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase));

        foreach (var project in projects)
        {
            var relative = Path.GetRelativePath(root, project).Replace(Path.DirectorySeparatorChar, '\\');
            Xunit.Assert.Contains(relative, solution, StringComparison.Ordinal);

            var projectDocument = XDocument.Load(project);
            foreach (var reference in projectDocument.Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")?.Value;
                Xunit.Assert.False(string.IsNullOrWhiteSpace(include));
                var referencedPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(project)!, include!));
                Xunit.Assert.True(File.Exists(referencedPath), $"Broken project reference: {relative} -> {include}");
            }
        }
    }

    [Fact]
    public void CleanupBuildPolicyAndActiveScriptsRemainEnforced()
    {
        var root = FindRepositoryRoot();
        var buildProps = File.ReadAllText(Path.Combine(root, "Directory.Build.props"));
        Xunit.Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", buildProps, StringComparison.Ordinal);

        var activeScripts = new[] { "run.cmd", "run.sh", "publish.cmd", "publish.sh" };
        foreach (var script in activeScripts)
        {
            var path = Path.Combine(root, script);
            Xunit.Assert.True(File.Exists(path), $"Active build script is missing: {script}");
            Xunit.Assert.Contains("package-native-plugins", File.ReadAllText(path), StringComparison.Ordinal);
        }

        var ci = File.ReadAllText(Path.Combine(root, ".github", "workflows", "ci.yml"));
        Xunit.Assert.Contains("scripts/package-native-plugins.mjs", ci, StringComparison.Ordinal);
    }
}
