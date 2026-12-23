using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class SemanticDependencyTests
{
    private static readonly IReadOnlyDictionary<string, string[]> AllowedReferences =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["tndrft.Kernel"] = [],
            ["tndrft.Editor.Contracts"] = [],
            ["tndrft.UI.Contracts"] = [],
            ["tndrft.Extensibility.Contracts"] = [],
            ["tndrft.Domain"] = ["tndrft.Kernel"],
            ["tndrft.Plugin.SDK"] = ["tndrft.ImportExport.Contracts", "tndrft.Kernel"],
            ["tndrft.Application"] = ["tndrft.Domain", "tndrft.Kernel"],
            ["tndrft.Extensibility"] =
            ["tndrft.Application", "tndrft.Domain", "tndrft.Extensibility.Contracts", "tndrft.Plugin.SDK", "tndrft.Plugin.UI.Contracts"],
            ["tndrft.Infrastructure"] =
            ["tndrft.Application", "tndrft.Domain", "tndrft.Extensibility.Contracts", "tndrft.Kernel"],
            ["tndrft.ImportExport"] = ["tndrft.Application", "tndrft.Domain", "tndrft.ImportExport.Contracts"],
            ["tndrft.Presentation"] =
            ["tndrft.Application", "tndrft.Domain", "tndrft.Editor.Contracts", "tndrft.Extensibility.Contracts"],
            ["tndrft.Avalonia.PluginAdapters"] =
            [
                "tndrft.Application", "tndrft.Domain", "tndrft.Extensibility", "tndrft.Extensibility.Contracts",
                "tndrft.Kernel", "tndrft.Plugin.SDK", "tndrft.UI.Contracts"
            ],
            ["tndrft.Avalonia"] =
            [
                "tndrft.Application", "tndrft.Domain", "tndrft.Editor.Contracts",
                "tndrft.Extensibility", "tndrft.Extensibility.Contracts", "tndrft.ImportExport", "tndrft.Infrastructure",
                "tndrft.Plugin.SDK", "tndrft.Plugin.UI.Contracts", "tndrft.Presentation", "tndrft.UI.Contracts"
            ],
            ["tndrft.ImportExport.Contracts"] = ["tndrft.Kernel"],
            ["tndrft.Plugin.UI.Contracts"] = ["tndrft.Plugin.SDK"],
            ["tndrft.Plugin.Code"] = ["tndrft.ImportExport.Contracts", "tndrft.Plugin.SDK"],
            ["tndrft.Plugin.Dictionary"] = ["tndrft.ImportExport.Contracts", "tndrft.Plugin.SDK", "tndrft.Plugin.UI.Contracts"],
            ["tndrft.Plugin.Docx"] = ["tndrft.ImportExport.Contracts", "tndrft.Plugin.SDK"],
            ["tndrft.Plugin.Lectern"] = ["tndrft.Plugin.SDK", "tndrft.Plugin.UI.Contracts"],
            ["tndrft.Plugin.Math"] = ["tndrft.ImportExport.Contracts", "tndrft.Plugin.SDK"],
            ["tndrft.Plugin.Media"] = ["tndrft.ImportExport.Contracts", "tndrft.Plugin.SDK"],
            ["tndrft.Plugin.Navigation"] = ["tndrft.Plugin.SDK", "tndrft.Plugin.UI.Contracts"]
        };

    [Fact]
    public void SourceProjectGraphIsAcyclicAndMatchesTheLayerPolicy()
    {
        var graph = ProjectGraph.Load();
        Assert.Equal(AllowedReferences.Keys.Order(), graph.Projects.Keys.Order());

        foreach (var (project, expected) in AllowedReferences)
        {
            Assert.Equal(expected.Order(), graph.Projects[project].References.Order());
        }

        graph.AssertAcyclic();
    }

    [Fact]
    public void CompiledtndrftAssemblyReferencesAreDeclaredAndReachable()
    {
        var graph = ProjectGraph.Load();
        var assemblyOwners = graph.Projects.Values.ToDictionary(project => project.AssemblyName, StringComparer.Ordinal);

        foreach (var project in graph.Projects.Values)
        {
            var assemblyPath = Path.Combine(
                Path.GetDirectoryName(project.Path)!, "bin", "Release", "net10.0", project.AssemblyName + ".dll");
            Assert.True(File.Exists(assemblyPath), $"Release assembly is missing for {project.Name}: {assemblyPath}");

            foreach (var reference in ReadAssemblyReferences(assemblyPath).Where(assemblyOwners.ContainsKey))
            {
                var referencedProject = assemblyOwners[reference].Name;
                Assert.True(
                    graph.IsReachable(project.Name, referencedProject),
                    $"{project.Name} uses {referencedProject}, but the declared project graph cannot reach it.");
            }
        }
    }

    private static HashSet<string> ReadAssemblyReferences(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        return metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
            .ToHashSet(StringComparer.Ordinal);
    }

    private sealed record ProjectNode(string Name, string AssemblyName, string Path, IReadOnlySet<string> References);

    private sealed class ProjectGraph(IReadOnlyDictionary<string, ProjectNode> projects)
    {
        public IReadOnlyDictionary<string, ProjectNode> Projects { get; } = projects;

        public static ProjectGraph Load()
        {
            var root = FindRepositoryRoot();
            var paths = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
                .Where(path => !ContainsBuildDirectory(path))
                .ToArray();
            var namesByPath = paths.ToDictionary(Path.GetFullPath, Path.GetFileNameWithoutExtension, PathComparer());
            var nodes = new Dictionary<string, ProjectNode>(StringComparer.Ordinal);

            foreach (var path in paths)
            {
                var document = XDocument.Load(path);
                var name = Path.GetFileNameWithoutExtension(path);
                var assemblyName = document.Descendants("AssemblyName").Select(element => element.Value).FirstOrDefault() ?? name;
                var references = document.Descendants("ProjectReference")
                    .Select(element => element.Attribute("Include")?.Value)
                    .Where(include => !string.IsNullOrWhiteSpace(include))
                    .Select(include => Path.GetFullPath(
                        include!.Replace('\\', Path.DirectorySeparatorChar),
                        Path.GetDirectoryName(path)!))
                    .Select(referencePath => namesByPath.TryGetValue(referencePath, out var owner)
                        ? owner!
                        : throw new InvalidDataException($"Broken project reference: {path} -> {referencePath}"))
                    .ToHashSet(StringComparer.Ordinal);
                nodes.Add(name, new ProjectNode(name, assemblyName, path, references));
            }

            return new ProjectGraph(nodes);
        }

        public bool IsReachable(string source, string target)
        {
            var pending = new Stack<string>(Projects[source].References);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (pending.TryPop(out var current))
            {
                if (!visited.Add(current)) continue;
                if (string.Equals(current, target, StringComparison.Ordinal)) return true;
                foreach (var next in Projects[current].References) pending.Push(next);
            }
            return false;
        }

        public void AssertAcyclic()
        {
            foreach (var project in Projects.Keys)
            {
                Assert.False(IsReachable(project, project), $"The project graph contains a cycle through {project}.");
            }
        }

        private static bool ContainsBuildDirectory(string path)
            => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment.Equals("bin", StringComparison.OrdinalIgnoreCase)
                    || segment.Equals("obj", StringComparison.OrdinalIgnoreCase));

        private static StringComparer PathComparer()
            => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private static string FindRepositoryRoot()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current is not null && !File.Exists(Path.Combine(current.FullName, "tndrft.sln")))
            {
                current = current.Parent;
            }
            return current?.FullName ?? throw new DirectoryNotFoundException("tndrft repository root was not found.");
        }
    }
}
