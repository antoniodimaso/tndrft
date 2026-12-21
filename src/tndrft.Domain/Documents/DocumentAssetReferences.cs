using System.Collections.Immutable;
using tndrft.Domain.Blocks;
namespace tndrft.Domain.Documents;

public static class DocumentAssetReferences
{
    public static IReadOnlySet<Guid> Collect(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new HashSet<Guid>();
        foreach (var state in document.PluginStates)
        {
            AddAssetIds(state.AssetIds, result);
        }
        foreach (var entry in document.PluginQuarantine)
        {
            AddPluginAssets(entry.AssetIds, entry.RecoveryRepresentation, result);
        }
        foreach (var page in document.Traverse().Where(node => node.Page is not null).Select(node => node.Page!))
        {
            CollectBlocks(page.Blocks, result);
        }
        return result;
    }

    public static IReadOnlySet<Guid> Collect(PageContent page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var result = new HashSet<Guid>();
        CollectBlocks(page.Blocks, result);
        return result;
    }

    public static ImmutableHashSet<Guid> CollectImmutable(PageContent page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var result = ImmutableHashSet.CreateBuilder<Guid>();
        CollectBlocks(page.Blocks, result);
        return result.ToImmutable();
    }

    public static DocumentProject RemoveUnreferenced(DocumentProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var referenced = Collect(project.Document);
        var unused = project.Assets.Keys.Where(id => !referenced.Contains(id)).ToArray();
        return unused.Length == 0
            ? project
            : project with { Assets = project.Assets.RemoveRange(unused) };
    }

    private static void CollectBlocks(IEnumerable<DocumentBlock> blocks, ISet<Guid> result)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case PluginBlock plugin:
                    AddPluginAssets(plugin.AssetIds, plugin.RecoveryRepresentation, result);
                    break;
                case ParagraphBlock paragraph:
                    CollectRuns(paragraph.Runs, result);
                    break;
                case ListBlock list:
                    foreach (var item in list.Items)
                    {
                        CollectRuns(item.Runs, result);
                    }
                    break;
            }
        }
    }

    private static void CollectRuns(IEnumerable<InlineRun> runs, ISet<Guid> result)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is { } plugin)
            {
                    AddPluginAssets(plugin.AssetIds, plugin.RecoveryRepresentation, result);
            }
        }
    }

    private static void AddPluginAssets(
        IEnumerable<Guid> assetIds,
        PluginRecoveryRepresentation? recoveryRepresentation,
        ISet<Guid> result)
    {
        foreach (var id in assetIds.Where(id => id != Guid.Empty))
        {
            result.Add(id);
        }
        if (recoveryRepresentation?.PreviewAssetId is Guid preview && preview != Guid.Empty)
        {
            result.Add(preview);
        }
    }

    private static void AddAssetIds(IEnumerable<Guid>? assetIds, HashSet<Guid> result)
    {
        if (assetIds is null) return;
        foreach (var id in assetIds)
        {
            if (id != Guid.Empty) result.Add(id);
        }
    }
}
