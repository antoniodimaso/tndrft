using System.Xml.Linq;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact]
    public void PluginLoaderDoesNotSelectAssembliesByBrandOrFrameworkPrefix()
    {
        var root = FindRepositoryRoot();
        var loader = File.ReadAllText(Path.Combine(
            root, "src", "tndrft.Extensibility", "Loading", "PluginLoader.cs"));

        Xunit.Assert.DoesNotContain("StartsWith(\"tndrft.", loader, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("StartsWith(\"Avalonia", loader, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("StartsWith(\"CommunityToolkit.", loader, StringComparison.Ordinal);
    }

    private static readonly string[] RemovedCompatibilitySymbols =
    [
        "tndrft.Plugin.Contracts",
        "tndrftServiceProvider",
        "tndrftArchiveMigrator",
        "LegacyContentJsonConverter",
        "LegacyDictionaryContentMigrator",
        "ProjectDocumentMigrator",
        "CheckLegacyArchiveRejection",
        "LegacyArchivesAreRejected"
    ];

    private static readonly string[] PluginIconNames =
    [
        "canvas.png",
        "code-block.png",
        "dictionary.png",
        "insert-image.png",
        "math-formula.png",
        "math-function.png"
    ];

    [Fact]
    public void ProductIdentityDoesNotLeakIntoProductionIdentifiers()
    {
        var root = FindRepositoryRoot();
        var brandedIdentifier = new System.Text.RegularExpressions.Regex(
            @"\bI?tndrft[A-Z][A-Za-z0-9_]*\b",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var sourceFiles = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}bundle{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

        foreach (var path in sourceFiles)
        {
            var match = brandedIdentifier.Match(File.ReadAllText(path));
            Xunit.Assert.False(match.Success, $"Product identity leaked into an identifier in {Path.GetRelativePath(root, path)}: {match.Value}");
        }
    }

    [Fact]
    public void UiCodeUsesExplicitTemplatePartsAndSemanticResources()
    {
        var root = FindRepositoryRoot();
        var sourceRoot = Path.Combine(root, "src");
        var files = Directory.EnumerateFiles(sourceRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        string[] visualTraversal = ["GetVisualDescendants", "GetVisualAncestors", "GetVisualParent"];
        var namedBrush = new System.Text.RegularExpressions.Regex(
            @"\bBrushes\.(?!ToDictionary\b)[A-Z][A-Za-z]+",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var colorLiteral = new System.Text.RegularExpressions.Regex(
            @"#[0-9A-Fa-f]{3,8}",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        foreach (var path in files)
        {
            var content = File.ReadAllText(path);
            foreach (var traversal in visualTraversal)
            {
                Xunit.Assert.DoesNotContain(traversal, content, StringComparison.Ordinal);
            }
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                Xunit.Assert.False(
                    namedBrush.IsMatch(content),
                    $"Named visual brush is scattered in {Path.GetRelativePath(root, path)}.");
            }
            if (path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith(Path.Combine("tndrft.Avalonia", "App.axaml"), StringComparison.OrdinalIgnoreCase))
            {
                Xunit.Assert.False(
                    colorLiteral.IsMatch(content),
                    $"Visual color literal is outside the semantic resource dictionary in {Path.GetRelativePath(root, path)}.");
            }
        }
    }

    [Fact]
    public void CoreAndHostDoNotRecognizeConcreteNativePlugins()
    {
        var root = FindRepositoryRoot();
        var pluginRoot = Path.Combine(root, "src", "tndrft.Plugins");
        var pluginIds = Directory.EnumerateFiles(pluginRoot, "plugin.json", SearchOption.AllDirectories)
            .Select(path => System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)))
            .Select(document => document.RootElement.GetProperty("id").GetString()!)
            .ToArray();
        var hostFiles = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => !path.StartsWith(pluginRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

        foreach (var path in hostFiles)
        {
            var content = File.ReadAllText(path);
            foreach (var pluginId in pluginIds)
            {
                Xunit.Assert.DoesNotContain(pluginId, content, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ProductionCodeCannotSwallowExceptionsOrBlockOnTasks()
    {
        var root = FindRepositoryRoot();
        var sourceFiles = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        var emptyCatch = new System.Text.RegularExpressions.Regex(
            @"catch\s*(?:\([^)]*\))?\s*\{\s*\}",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        string[] blockingPatterns = [".GetAwaiter().GetResult()", ".Wait("];

        foreach (var path in sourceFiles)
        {
            var content = File.ReadAllText(path);
            Xunit.Assert.False(
                emptyCatch.IsMatch(content),
                $"Production code contains an empty catch in {Path.GetRelativePath(root, path)}.");
            foreach (var pattern in blockingPatterns)
            {
                Xunit.Assert.DoesNotContain(pattern, content, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ApplicationLayerDoesNotPerformConcreteFileSystemIo()
    {
        var root = FindRepositoryRoot();
        var files = Directory.EnumerateFiles(
            Path.Combine(root, "src", "tndrft.Application"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        string[] forbidden = ["File.", "Directory.", "FileStream"];

        foreach (var path in files)
        {
            var content = File.ReadAllText(path);
            foreach (var api in forbidden)
                Xunit.Assert.DoesNotContain(api, content, StringComparison.Ordinal);
        }
    }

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

        Xunit.Assert.False(Directory.Exists(Path.Combine(root, "tools", "tndrft.Migrator")));
    }

    [Fact]
    public void PluginIconsAreOwnedByTheirPackages()
    {
        var root = FindRepositoryRoot();
        foreach (var icon in PluginIconNames)
        {
            var hostPath = Path.Combine(root, "src", "tndrft.Avalonia", "Assets", "Icons", icon);
            Xunit.Assert.False(File.Exists(hostPath), $"Host still contains the plug-in-owned icon: {icon}");

            var pluginPath = Directory.EnumerateFiles(
                    Path.Combine(root, "src", "tndrft.Plugins"),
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
    public void DesktopAndNativePluginPngsHaveRecordedAttributions()
    {
        var root = FindRepositoryRoot();
        var notices = File.ReadAllText(Path.Combine(root, "docs", "THIRD_PARTY_ASSETS.md"));
        var assetDirectories = Directory.EnumerateDirectories(Path.Combine(root, "src", "tndrft.Plugins"))
            .Select(path => Path.Combine(path, "Assets"))
            .Where(Directory.Exists)
            .Append(Path.Combine(root, "src", "tndrft.Avalonia", "Assets"));

        foreach (var directory in assetDirectories)
        {
            foreach (var asset in Directory.EnumerateFiles(directory, "*.png", SearchOption.AllDirectories))
            {
                var path = Path.GetRelativePath(root, asset).Replace(Path.DirectorySeparatorChar, '/');
                Xunit.Assert.Contains($"`{path}`", notices, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void SolutionProjectsAndProjectReferencesRemainConsistent()
    {
        var root = FindRepositoryRoot();
        var solution = File.ReadAllText(Path.Combine(root, "tndrft.sln"));
        var projects = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

        foreach (var project in projects)
        {
            var relative = Path.GetRelativePath(root, project).Replace(Path.DirectorySeparatorChar, '\\');
            Xunit.Assert.Contains(relative, solution, StringComparison.Ordinal);

            var projectDocument = XDocument.Load(project);
            foreach (var reference in projectDocument.Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")?.Value;
                Xunit.Assert.False(string.IsNullOrWhiteSpace(include));
                var referencedPath = Path.GetFullPath(
                    include!.Replace('\\', Path.DirectorySeparatorChar),
                    Path.GetDirectoryName(project)!);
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

        var activeScripts = new[] { "publish.cmd", "publish.sh" };
        foreach (var script in activeScripts)
        {
            var path = Path.Combine(root, script);
            Xunit.Assert.True(File.Exists(path), $"Active build script is missing: {script}");
            Xunit.Assert.Contains("package-native-plugins", File.ReadAllText(path), StringComparison.Ordinal);
        }

        var ci = File.ReadAllText(Path.Combine(root, ".github", "workflows", "ci.yml"));
        Xunit.Assert.Contains("scripts/package-native-plugins.mjs", ci, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginSdkPublishesMinorFiveOneWithAStableMajorAssemblyContract()
    {
        var root = FindRepositoryRoot();
        var project = XDocument.Load(Path.Combine(root, "src", "tndrft.Plugin.SDK", "tndrft.Plugin.SDK.csproj"));
        var properties = project.Descendants("PropertyGroup").SelectMany(group => group.Elements())
            .Where(element => element.Name.LocalName is "Version" or "AssemblyVersion" or "FileVersion" or "InformationalVersion")
            .ToDictionary(element => element.Name.LocalName, element => element.Value.Trim(), StringComparer.Ordinal);
        Xunit.Assert.Equal("7.0.0", properties["Version"]);
        Xunit.Assert.Equal("7.0.0.0", properties["AssemblyVersion"]);
        Xunit.Assert.Equal("7.0.0.0", properties["FileVersion"]);
        Xunit.Assert.Equal("7.0.0", properties["InformationalVersion"]);
        Xunit.Assert.False(File.Exists(Path.Combine(root, "docs", "PLUGIN_SDK_2_1.md")));
        Xunit.Assert.False(File.Exists(Path.Combine(root, "docs", "PLUGIN_SDK_4_0_MIGRATION.md")));
        var security = File.ReadAllText(Path.Combine(root, "docs", "PLUGIN_SECURITY.md"));
        Xunit.Assert.Contains("requires SDK major version 7", security, StringComparison.Ordinal);
        Xunit.Assert.Contains("SDK 6.x and earlier packages are rejected explicitly", security, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginSdkFiveZeroToolbarConstructorRemainsSourceAndBinaryCompatible()
    {
        var constructor = typeof(tndrft.Plugin.SDK.PluginToolbarButtonContribution).GetConstructor(
            [typeof(string), typeof(string), typeof(string), typeof(int), typeof(string), typeof(string)]);

        Xunit.Assert.NotNull(constructor);
        var contribution = new tndrft.Plugin.SDK.PluginToolbarButtonContribution(
            "test.toolbar.button", "test.command", "Test");
        Xunit.Assert.Equal(
            tndrft.Plugin.SDK.PluginToolbarButtonLayout.Compact,
            contribution.Layout);
    }
}
