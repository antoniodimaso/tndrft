using MERD.Domain.Blocks;
using System.Text.Json.Nodes;

namespace MERD.Domain.Documents;

public static class DocumentAssetReferences
{
    public static IReadOnlySet<Guid> Collect(MerdDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new HashSet<Guid>();
        foreach (var state in document.PluginStates)
        {
            CollectJsonAssetIds(state.Data, result);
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

    public static int RemoveUnreferenced(MerdProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var referenced = Collect(project.Document);
        var unused = project.Assets.Keys.Where(id => !referenced.Contains(id)).ToArray();
        foreach (var id in unused)
        {
            project.Assets.Remove(id);
        }
        return unused.Length;
    }

    private static void CollectBlocks(IEnumerable<DocumentBlock> blocks, HashSet<Guid> result)
    {
        var pending = new Stack<DocumentBlock>(blocks.Reverse());
        while (pending.TryPop(out var block))
        {
            switch (block)
            {
                case ImageBlock image:
                    result.Add(image.AssetId);
                    break;
                case PluginBlock plugin:
                    AddPluginAssets(plugin.AssetIds, plugin.Fallback, result);
                    CollectJsonAssetIds(plugin.Data, result);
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
                    for (var index = definition.Blocks.Count - 1; index >= 0; index--)
                    {
                        pending.Push(definition.Blocks[index]);
                    }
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
                CollectJsonAssetIds(plugin.Data, result);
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

    private static void CollectJsonAssetIds(JsonNode? root, HashSet<Guid> result)
    {
        if (root is null) return;
        var pending = new Stack<JsonNode>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                case JsonValue value when value.TryGetValue<string>(out var text)
                    && Guid.TryParse(text, out var id)
                    && id != Guid.Empty:
                    result.Add(id);
                    break;
                case JsonObject value:
                    foreach (var child in value.Select(item => item.Value).OfType<JsonNode>()) pending.Push(child);
                    break;
                case JsonArray value:
                    foreach (var child in value.OfType<JsonNode>()) pending.Push(child);
                    break;
            }
        }
    }
}
