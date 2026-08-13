using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class MerdArchitectureTests
{
    [Fact] public void ProjectDependencyBoundaries() => CheckProjectBoundaries();
    [Fact] public void EditorPluginOwnershipBoundaries() => CheckEditorPluginOwnership();

    [Fact]
    public void CoreProjectsTreatWarningsAsErrors()
    {
        foreach (var project in new[]
                 {
                     "src/MERD.Kernel/MERD.Kernel.csproj",
                     "src/MERD.Domain/MERD.Domain.csproj",
                     "src/MERD.Plugin.SDK/MERD.Plugin.SDK.csproj"
                 })
        {
            var source = File.ReadAllText(Path.Combine(
                FindRepositoryRoot(),
                project.Replace('/', Path.DirectorySeparatorChar)));
            Assert(source.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", StringComparison.Ordinal),
                $"Core project must compile with warnings as errors: {project}");
        }
    }
}
