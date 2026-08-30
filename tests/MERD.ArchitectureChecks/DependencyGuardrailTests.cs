using System.Xml.Linq;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact] public void ProjectDependencyBoundaries() => CheckProjectBoundaries();
    [Fact] public void EditorPluginOwnershipBoundaries() => CheckEditorPluginOwnership();

    [Fact]
    public void CoreProjectsTreatWarningsAsErrors()
    {
        var root = FindRepositoryRoot();
        var sharedProperties = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        Xunit.Assert.Equal(
            "true",
            sharedProperties.Descendants("TreatWarningsAsErrors").Single().Value,
            ignoreCase: true);

        foreach (var project in new[]
                 {
                     "src/MERD.Kernel/MERD.Kernel.csproj",
                     "src/MERD.Domain/MERD.Domain.csproj",
                     "src/MERD.Plugin.SDK/MERD.Plugin.SDK.csproj"
                 })
        {
            var document = XDocument.Load(Path.Combine(root, project.Replace('/', Path.DirectorySeparatorChar)));
            Xunit.Assert.DoesNotContain(
                document.Descendants("TreatWarningsAsErrors"),
                property => bool.TryParse(property.Value, out var enabled) && !enabled);
        }
    }
}
