using System.Diagnostics;
using System.Collections.Immutable;
using System.Text.Json;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Infrastructure.Storage;

const double allowedRegression = 1.20;
var baselinePath = args.Length == 2 && args[0] == "--verify"
    ? Path.GetFullPath(args[1])
    : null;
var project = CreateProject(pageCount: 200, paragraphsPerPage: 24);
var temporary = Path.Combine(Path.GetTempPath(), $"merd-benchmark-{Guid.NewGuid():N}.merd");
try
{
    _ = DocumentSnapshot.Create(project);
    _ = DocumentIndex.Build(project);

    var results = new[]
    {
        Measure("snapshot-medium", 3, () => _ = DocumentSnapshot.Create(project)),
        Measure("index-medium", 100, () => _ = DocumentIndex.Build(project)),
        Measure("save-medium", 5, () =>
            new MerdPackageRepository().SaveAsync(temporary, project).GetAwaiter().GetResult())
    };

    Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    if (baselinePath is null) return 0;

    var baseline = JsonSerializer.Deserialize<Metric[]>(await File.ReadAllTextAsync(baselinePath), JsonOptions())
        ?? throw new InvalidDataException("The performance baseline is invalid.");
    var failures = new List<string>();
    foreach (var result in results)
    {
        var expected = baseline.Single(item => item.Name == result.Name);
        if (result.ElapsedMilliseconds > expected.ElapsedMilliseconds * allowedRegression)
            failures.Add($"{result.Name} time: {result.ElapsedMilliseconds:F2} ms > 120% of {expected.ElapsedMilliseconds:F2} ms");
        if (result.AllocatedBytes > expected.AllocatedBytes * allowedRegression)
            failures.Add($"{result.Name} allocations: {result.AllocatedBytes} > 120% of {expected.AllocatedBytes}");
    }
    foreach (var failure in failures) Console.Error.WriteLine(failure);
    return failures.Count == 0 ? 0 : 1;
}
finally
{
    if (File.Exists(temporary)) File.Delete(temporary);
}

static Metric Measure(string name, int iterations, Action action)
{
    // Warm up JIT and one-time runtime initialization before timing. Without
    // this, the small structural benchmark can fail its gate because of setup
    // noise rather than a product regression.
    action();
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
    var timer = Stopwatch.StartNew();
    for (var index = 0; index < iterations; index++) action();
    timer.Stop();
    return new Metric(name, timer.Elapsed.TotalMilliseconds / iterations,
        (GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore) / iterations);
}

static MerdProject CreateProject(int pageCount, int paragraphsPerPage)
{
    var pages = System.Collections.Immutable.ImmutableArray.CreateBuilder<DocumentNode>(pageCount);
    for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
    {
        var page = DocumentNode.PageNode($"Page {pageIndex + 1}");
        page = page with
        {
            Page = page.Page! with
            {
                Blocks = Enumerable.Range(0, paragraphsPerPage)
                    .Select(paragraph => (DocumentBlock)ParagraphBlock.FromText(
                        $"Paragraph {paragraph + 1} on page {pageIndex + 1}: deterministic benchmark content."))
                    .ToImmutableArray()
            }
        };
        pages.Add(page);
    }
    var chapter = DocumentNode.Chapter("Benchmark") with { Children = pages.ToImmutable() };
    return new MerdProject { Document = new MerdDocument { Title = "Benchmark", Nodes = [chapter] } };
}

static JsonSerializerOptions JsonOptions() => new(JsonSerializerDefaults.Web)
{
    PropertyNameCaseInsensitive = true
};

internal sealed record Metric(string Name, double ElapsedMilliseconds, long AllocatedBytes);
