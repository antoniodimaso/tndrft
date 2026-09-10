using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Docking;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Editor.Contracts;
using MERD.ImportExport.Markdown;
using MERD.Infrastructure.Storage;
using MERD.Kernel;
using MERD.Extensibility.Services;
using MERD.Plugin.Hyperlinks;
using MERD.Plugin.SDK;

const double allowedTimeRegression = 1.15;
const double allowedAllocationRegression = 1.10;
const long largeAssetBytes = 64L * 1024L * 1024L;
var baselinePath = args.Length == 2 && args[0] == "--verify"
    ? Path.GetFullPath(args[1])
    : null;
var root = Path.Combine(Path.GetTempPath(), $"merd-benchmark-{Guid.NewGuid():N}");
Directory.CreateDirectory(root);
try
{
    var project = CreateProject(pageCount: 200, paragraphsPerPage: 24);
    var pluginProject = CreateProject(pageCount: 100, paragraphsPerPage: 12, pluginBlocksPerPage: 8);
    var repository = new ProjectPackageRepository();
    var mediumPackage = Path.Combine(root, "medium.merd");
    var largeAssetPath = Path.Combine(root, "large-asset.bin");
    var largeHash = await CreateZeroFileAsync(largeAssetPath, largeAssetBytes);
    var largeAsset = ProjectAsset.FromContent(
        Guid.NewGuid(), "large-asset.bin", "application/octet-stream",
        new FileAssetContent(largeAssetPath, largeAssetBytes, largeHash));
    var largeProject = DocumentProject.CreateNew("64 MiB benchmark").AddAsset(largeAsset);
    var largePackage = Path.Combine(root, "large.merd");
    await repository.SaveAsync(largePackage, largeProject);

    var markdownPath = Path.Combine(root, "benchmark.md");
    var markdownExporter = new MarkdownExporter();
    await markdownExporter.ExportAsync(project, markdownPath);
    var markdownImporter = new MarkdownImporter();
    var envelope = new EditorEnvelope(EditorMessageTypes.StatusChanged, new JsonObject
    {
        ["pageId"] = Guid.NewGuid(),
        ["wordCount"] = 2500,
        ["characterCount"] = 18000,
        ["canUndo"] = true,
        ["canRedo"] = false
    });
    var editorJson = JsonSerializer.Serialize(envelope, JsonOptions());
    var assetIdNodes = new Dictionary<int, JsonObject>
    {
        [1_000] = CreateAssetIdNode(1_000),
        [10_000] = CreateAssetIdNode(10_000)
    };
    var quarantineContentIds = Enumerable.Range(0, 5_000)
        .Select(_ => Guid.NewGuid())
        .ToArray();
    var quarantineEntries = Enumerable.Range(0, 10_000)
        .Select(index => CreateQuarantineEntry(quarantineContentIds[index % quarantineContentIds.Length]))
        .ToImmutableArray();
    var deepHyperlinkSnapshot = CreateDeepHyperlinkSnapshot(depth: 256);
    var maximumToolbarGroupExtents = Enumerable.Repeat(48d, 1_024).ToArray();

    _ = DocumentSnapshot.Create(project);
    _ = DocumentIndex.Build(project);
    var results = new[]
    {
        Measure("snapshot-medium", 3, () => _ = DocumentSnapshot.Create(project)),
        Measure("index-medium", 100, () => _ = DocumentIndex.Build(project)),
        Measure("save-medium", 5, () =>
            repository.SaveAsync(mediumPackage, project).GetAwaiter().GetResult()),
        Measure("save-asset-64mib", 1, () =>
            repository.SaveAsync(Path.Combine(root, "large-save.merd"), largeProject).GetAwaiter().GetResult()),
        Measure("load-asset-64mib", 1, () =>
            repository.LoadAsync(largePackage).GetAwaiter().GetResult()),
        Measure("markdown-import-medium", 5, () =>
            markdownImporter.ImportAsync(markdownPath).GetAwaiter().GetResult()),
        Measure("markdown-export-medium", 5, () =>
            markdownExporter.ExportAsync(project, Path.Combine(root, "export.md")).GetAwaiter().GetResult()),
        Measure("parse-asset-ids-1000", 5, () =>
            _ = TiptapPluginContentMapper.FromPluginBlockNode(assetIdNodes[1_000].DeepClone().AsObject())),
        Measure("parse-asset-ids-10000", 2, () =>
            _ = TiptapPluginContentMapper.FromPluginBlockNode(assetIdNodes[10_000].DeepClone().AsObject())),
        Measure("quarantine-dedupe-10000", 3, () =>
        {
            var accumulator = new PluginQuarantineAccumulator([]);
            foreach (var entry in quarantineEntries) accumulator.Add(entry);
            _ = accumulator.ToImmutable();
        }),
        Measure("markdown-export-plugin-blocks", 3, () =>
            markdownExporter.ExportAsync(pluginProject, Path.Combine(root, "plugin-export.md"))
                .GetAwaiter().GetResult()),
        Measure("hyperlinks-deep-pages", 10, () =>
            _ = HyperlinkWorkflow.Pages(deepHyperlinkSnapshot)),
        Measure("toolbar-pagination-1024", 1_000, () =>
            _ = ToolbarPagePartitioner.Partition(maximumToolbarGroupExtents, 960)),
        Measure("editor-envelope", 10_000, () =>
        {
            _ = JsonSerializer.Serialize(envelope, JsonOptions());
            _ = JsonSerializer.Deserialize<EditorEnvelope>(editorJson, JsonOptions());
        })
    };

    Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    if (baselinePath is null) return 0;

    var baseline = JsonSerializer.Deserialize<Metric[]>(await File.ReadAllTextAsync(baselinePath), JsonOptions())
        ?? throw new InvalidDataException("The performance baseline is invalid.");
    var failures = new List<string>();
    foreach (var result in results)
    {
        var expected = baseline.SingleOrDefault(item => item.Name == result.Name);
        if (expected is null)
        {
            failures.Add($"{result.Name}: missing baseline");
            continue;
        }
        if (result.ElapsedMilliseconds > expected.ElapsedMilliseconds * allowedTimeRegression)
            failures.Add($"{result.Name} time: {result.ElapsedMilliseconds:F2} ms > 115% of {expected.ElapsedMilliseconds:F2} ms");
        if (result.AllocatedBytes > expected.AllocatedBytes * allowedAllocationRegression)
            failures.Add($"{result.Name} allocations: {result.AllocatedBytes} > 110% of {expected.AllocatedBytes}");
    }
    foreach (var missing in baseline.Where(item => results.All(result => result.Name != item.Name)))
        failures.Add($"{missing.Name}: obsolete baseline");
    foreach (var failure in failures) Console.Error.WriteLine(failure);
    return failures.Count == 0 ? 0 : 1;
}
finally
{
    Directory.Delete(root, recursive: true);
}

static Metric Measure(string name, int iterations, Action action)
{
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

static DocumentProject CreateProject(int pageCount, int paragraphsPerPage, int pluginBlocksPerPage = 0)
{
    var pages = ImmutableArray.CreateBuilder<DocumentNode>(pageCount);
    for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
    {
        var page = DocumentNode.PageNode($"Page {pageIndex + 1}");
        var blocks = Enumerable.Range(0, paragraphsPerPage)
            .Select(paragraph => (DocumentBlock)ParagraphBlock.FromText(
                $"Paragraph {paragraph + 1} on page {pageIndex + 1}: deterministic benchmark content."))
            .Concat(Enumerable.Range(0, pluginBlocksPerPage)
                .Select(pluginIndex => (DocumentBlock)PluginBlock.Create(
                    "benchmark.plugin", $"content-{pluginIndex}", 1, PluginPayload.EmptyObject)))
            .ToImmutableArray();
        page = page with
        {
            Page = page.Page! with
            {
                Blocks = blocks
            }
        };
        pages.Add(page);
    }
    var chapter = DocumentNode.Chapter("Benchmark") with { Children = pages.ToImmutable() };
    return DocumentProject.Rehydrate(new ProjectDocument { Title = "Benchmark", Nodes = [chapter] }, []);
}

static JsonObject CreateAssetIdNode(int count)
{
    var assetIds = new JsonArray();
    for (var index = 0; index < count; index++)
        assetIds.Add(Guid.NewGuid().ToString("D"));
    return new JsonObject
    {
        ["type"] = "pluginBlock",
        ["attrs"] = new JsonObject
        {
            ["blockId"] = Guid.NewGuid().ToString("D"),
            ["pluginId"] = "benchmark.plugin",
            ["typeId"] = "content",
            ["schemaVersion"] = 1,
            ["data"] = new JsonObject(),
            ["assetIds"] = assetIds
        }
    };
}

static PluginQuarantineEntry CreateQuarantineEntry(Guid contentId)
    => new()
    {
        Scope = PluginQuarantineScope.Block,
        ContentId = contentId,
        PluginId = "benchmark.plugin",
        TypeId = "content",
        SchemaVersion = 1,
        Reason = "benchmark",
        Data = PluginPayload.EmptyObject,
        AssetIds = []
    };

static PluginDocumentSnapshot CreateDeepHyperlinkSnapshot(int depth)
{
    var page = new PluginDocumentNodeSnapshot(
        Guid.NewGuid(), "Deep page", PluginDocumentNodeKind.Page, Guid.NewGuid(), [], []);
    for (var index = depth; index >= 1; index--)
    {
        page = new PluginDocumentNodeSnapshot(
            Guid.NewGuid(), $"Section {index}", PluginDocumentNodeKind.Section, null, [], [page]);
    }
    return new PluginDocumentSnapshot(
        Guid.NewGuid(), "Deep benchmark", 1, null, [page], []);
}

static async Task<ContentHash> CreateZeroFileAsync(string path, long length)
{
    var buffer = new byte[64 * 1024];
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    await using var stream = new FileStream(
        path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
        buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan);
    for (long written = 0; written < length; written += buffer.Length)
    {
        var count = (int)Math.Min(buffer.Length, length - written);
        await stream.WriteAsync(buffer.AsMemory(0, count));
        hash.AppendData(buffer, 0, count);
    }
    return new ContentHash(Convert.ToHexString(hash.GetHashAndReset()));
}

static JsonSerializerOptions JsonOptions() => new(JsonSerializerDefaults.Web)
{
    PropertyNameCaseInsensitive = true
};

internal sealed class FileAssetContent(
    string path,
    long length,
    ContentHash hash) : IAssetContent
{
    public long Length { get; } = length;
    public ContentHash Hash { get; } = hash;
    public ReadOnlyMemory<byte>? TryGetMemory() => null;
    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<Stream>(new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan));
    }
}

internal sealed record Metric(string Name, double ElapsedMilliseconds, long AllocatedBytes);
