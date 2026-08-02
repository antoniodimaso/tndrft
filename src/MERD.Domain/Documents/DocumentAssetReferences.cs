using MERD.Domain.Blocks;

namespace MERD.Domain.Documents;

public static class DocumentAssetReferences
{
    public static IReadOnlySet<Guid> Collect(MerdDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new HashSet<Guid>();
        foreach (var page in document.Traverse().Where(node => node.Page is not null).Select(node => node.Page!))
        {
            CollectBlocks(page.Blocks, result);
        }
        return result;
    }

    private static void CollectBlocks(IEnumerable<DocumentBlock> blocks, HashSet<Guid> result)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case ImageBlock image:
                    result.Add(image.AssetId);
                    break;
                case PluginBlock plugin:
                    AddPluginAssets(plugin.AssetIds, plugin.Fallback, result);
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
                case DefinitionBlock definition:
                    CollectBlocks(definition.Blocks, result);
                    break;
            }
        }
    }

    private static void CollectRuns(IEnumerable<InlineRun> runs, HashSet<Guid> result)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is { } plugin)
            {
                AddPluginAssets(plugin.AssetIds, plugin.Fallback, result);
            }
        }
    }

    private static void AddPluginAssets(
        IEnumerable<Guid> assetIds,
        PluginContentFallback? fallback,
        HashSet<Guid> result)
    {
        foreach (var id in assetIds.Where(id => id != Guid.Empty))
        {
            result.Add(id);
        }
        if (fallback?.PreviewAssetId is Guid preview && preview != Guid.Empty)
        {
            result.Add(preview);
        }
    }
}
