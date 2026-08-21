using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class SemanticDependencyTests
{
    private static readonly IReadOnlyDictionary<string, string[]> AllowedReferences =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["MERD.Kernel"] = [],
            ["MERD.Editor.Contracts"] = [],
            ["MERD.UI.Contracts"] = [],
            ["MERD.Extensibility.Contracts"] = [],
            ["MERD.Domain"] = ["MERD.Kernel"],
            ["MERD.Plugin.SDK"] = ["MERD.ImportExport.Contracts", "MERD.Kernel"],
            ["MERD.Application"] = ["MERD.Domain", "MERD.Kernel"],
            ["MERD.Extensibility"] =
            ["MERD.Application", "MERD.Domain", "MERD.Extensibility.Contracts", "MERD.Plugin.SDK", "MERD.Plugin.UI.Contracts"],
            ["MERD.Infrastructure"] =
            ["MERD.Application", "MERD.Domain", "MERD.Extensibility.Contracts", "MERD.Kernel"],
            ["MERD.ImportExport"] = ["MERD.Application", "MERD.Domain", "MERD.ImportExport.Contracts"],
            ["MERD.Presentation"] =
            ["MERD.Application", "MERD.Domain", "MERD.Editor.Contracts", "MERD.Extensibility.Contracts"],
            ["MERD.Avalonia.PluginAdapters"] =
            [
                "MERD.Application", "MERD.Domain", "MERD.Extensibility", "MERD.Extensibility.Contracts",
                "MERD.Kernel", "MERD.Plugin.SDK", "MERD.UI.Contracts"
            ],
            ["MERD.Avalonia"] =
            [
                "MERD.Application", "MERD.Domain", "MERD.Editor.Contracts",
                "MERD.Extensibility", "MERD.Extensibility.Contracts", "MERD.ImportExport", "MERD.Infrastructure",
                "MERD.Plugin.SDK", "MERD.Plugin.UI.Contracts", "MERD.Presentation", "MERD.UI.Contracts"
            ],
            ["MERD.ImportExport.Contracts"] = ["MERD.Kernel"],
            ["MERD.Plugin.UI.Contracts"] = ["MERD.Plugin.SDK"],
            ["MERD.Plugin.Code"] = ["MERD.ImportExport.Contracts", "MERD.Plugin.SDK"],
            ["MERD.Plugin.Dictionary"] = ["MERD.ImportExport.Contracts", "MERD.Plugin.SDK", "MERD.Plugin.UI.Contracts"],
            ["MERD.Plugin.Docx"] = ["MERD.ImportExport.Contracts", "MERD.Plugin.SDK"],
            ["MERD.Plugin.Lectern"] = ["MERD.Plugin.SDK", "MERD.Plugin.UI.Contracts"],
            ["MERD.Plugin.Math"] = ["MERD.ImportExport.Contracts", "MERD.Plugin.SDK"],
            ["MERD.Plugin.Media"] = ["MERD.ImportExport.Contracts", "MERD.Plugin.SDK"],
            ["MERD.Plugin.Navigation"] = ["MERD.Plugin.SDK", "MERD.Plugin.UI.Contracts"],
            ["MERD.Plugin.Hyperlinks"] =
            ["MERD.ImportExport.Contracts", "MERD.Plugin.SDK", "MERD.Plugin.UI.Contracts"]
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
    public void CompiledMerdAssemblyReferencesAreDeclaredAndReachable()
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
                    .Select(include => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, include!)))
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
            while (current is not null && !File.Exists(Path.Combine(current.FullName, "MERD.sln")))
            {
                current = current.Parent;
            }
            return current?.FullName ?? throw new DirectoryNotFoundException("MERD repository root was not found.");
        }
    }
}
