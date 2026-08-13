using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class MerdArchitectureTests
{
    [Fact]
    public void FacadeMetricsStayWithinTheVersionedRegressionBudget()
    {
        var root = FindRepositoryRoot();
        var baselinePath = Path.Combine(root, "tests", "MERD.ArchitectureChecks", "decomposition-baseline.json");
        using var baseline = JsonDocument.Parse(File.ReadAllText(baselinePath));
        var threshold = baseline.RootElement.GetProperty("regressionThresholdPercent").GetDouble() / 100d;
        var facades = baseline.RootElement.GetProperty("facades");

        foreach (var facade in facades.EnumerateObject())
        {
            var relativePath = facade.Value.GetProperty("path").GetString()
                ?? throw new InvalidDataException($"The baseline path for {facade.Name} is missing.");
            var source = File.ReadAllLines(Path.Combine(root, relativePath));
            var current = new
            {
                Lines = source.Length,
                PublicDeclarations = source.Count(line => PublicDeclarationPattern().IsMatch(line)),
                PrivateReadonlyFields = source.Count(line => PrivateReadonlyPattern().IsMatch(line))
            };

            AssertWithinBudget(facade.Name, "lines", current.Lines, facade.Value.GetProperty("lines").GetInt32(), threshold);
            AssertWithinBudget(facade.Name, "public declarations", current.PublicDeclarations,
                facade.Value.GetProperty("publicDeclarations").GetInt32(), threshold);
            AssertWithinBudget(facade.Name, "private readonly fields", current.PrivateReadonlyFields,
                facade.Value.GetProperty("privateReadonlyFields").GetInt32(), threshold);
        }
    }

    [Fact]
    public void DecomposedFacadesDoNotReintroduceManualPartials()
    {
        var root = FindRepositoryRoot();
        var paths = new[]
        {
            Path.Combine(root, "src", "MERD.Avalonia", "Editor", "NativeWebEditorGateway.cs"),
            Path.Combine(root, "src", "MERD.Avalonia", "Editor", "TiptapDocumentMapper.cs"),
            Path.Combine(root, "src", "MERD.Avalonia.PluginAdapters", "PluginAdapters", "Lectern", "LecternView.axaml.cs")
        };

        Xunit.Assert.DoesNotContain(paths, path =>
            path.EndsWith("LecternView.axaml.cs", StringComparison.Ordinal)
                ? false
                : File.ReadAllText(path).Contains("partial class", StringComparison.Ordinal));
    }

    private static void AssertWithinBudget(string facade, string metric, int current, int baseline, double threshold)
    {
        var limit = baseline == 0 ? 0 : Math.Max(1, (int)Math.Floor(baseline * (1d + threshold)));
        Xunit.Assert.True(current <= limit,
            $"{facade} {metric} grew from {baseline} to {current}; the allowed limit is {limit}.");
    }

    [GeneratedRegex("^\\s*public\\s+")]
    private static partial Regex PublicDeclarationPattern();

    [GeneratedRegex("^\\s*private\\s+readonly\\s+")]
    private static partial Regex PrivateReadonlyPattern();
}
