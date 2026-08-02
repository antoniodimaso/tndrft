using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Extensibility.Documents;

public enum PluginDataScope
{
    Block,
    Inline,
    DocumentState
}

public sealed record PluginContentRequirement(
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginDataScope Scope);

public static class DocumentPluginReferences
{
    public static IReadOnlyList<PluginContentRequirement> Collect(MerdDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new Dictionary<string, PluginContentRequirement>(StringComparer.Ordinal);
        foreach (var state in document.PluginStates)
        {
            Add(result, state.PluginId, state.TypeId, state.SchemaVersion, PluginDataScope.DocumentState);
        }
        foreach (var page in document.Traverse().Where(node => node.Page is not null).Select(node => node.Page!))
        {
            CollectBlocks(page.Blocks, result);
        }
        return result.Values
            .OrderBy(item => item.PluginId, StringComparer.Ordinal)
            .ThenBy(item => item.TypeId, StringComparer.Ordinal)
            .ThenBy(item => item.Scope)
            .ToArray();
    }

    private static void CollectBlocks(IEnumerable<DocumentBlock> blocks, Dictionary<string, PluginContentRequirement> result)
    {
        var pending = new Stack<DocumentBlock>(blocks.Reverse());
        while (pending.TryPop(out var block))
        {
            switch (block)
            {
                case PluginBlock plugin:
                    Add(result, plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, PluginDataScope.Block);
                    break;
                case ParagraphBlock paragraph:
                    CollectRuns(paragraph.Runs, result);
                    break;
                case ListBlock list:
                    foreach (var item in list.Items) CollectRuns(item.Runs, result);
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

    private static void CollectRuns(IEnumerable<InlineRun> runs, Dictionary<string, PluginContentRequirement> result)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is { } plugin)
            {
                Add(result, plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, PluginDataScope.Inline);
            }
        }
    }

    private static void Add(
        Dictionary<string, PluginContentRequirement> result,
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginDataScope scope)
    {
        var key = $"{pluginId}:{typeId}:{scope}";
        if (!result.TryGetValue(key, out var existing) || schemaVersion > existing.SchemaVersion)
        {
            result[key] = new PluginContentRequirement(pluginId, typeId, schemaVersion, scope);
        }
    }
}
