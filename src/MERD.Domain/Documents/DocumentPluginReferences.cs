using MERD.Domain.Blocks;

namespace MERD.Domain.Documents;

public sealed record PluginContentRequirement(string PluginId, string TypeId, int SchemaVersion, bool Inline);

public static class DocumentPluginReferences
{
    public static IReadOnlyList<PluginContentRequirement> Collect(MerdDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = new Dictionary<string, PluginContentRequirement>(StringComparer.Ordinal);
        foreach (var page in document.Traverse().Where(node => node.Page is not null).Select(node => node.Page!))
        {
            CollectBlocks(page.Blocks, result);
        }
        return result.Values
            .OrderBy(item => item.PluginId, StringComparer.Ordinal)
            .ThenBy(item => item.TypeId, StringComparer.Ordinal)
            .ThenBy(item => item.Inline)
            .ToArray();
    }

    private static void CollectBlocks(
        IEnumerable<DocumentBlock> blocks,
        Dictionary<string, PluginContentRequirement> result)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case PluginBlock plugin:
                    Add(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, false, result);
                    break;
                case ParagraphBlock paragraph:
                    CollectRuns(paragraph.Runs, result);
                    break;
                case ListBlock list:
                    foreach (var item in list.Items) CollectRuns(item.Runs, result);
                    break;
                case DefinitionBlock definition:
                    CollectBlocks(definition.Blocks, result);
                    break;
            }
        }
    }

    private static void CollectRuns(
        IEnumerable<InlineRun> runs,
        Dictionary<string, PluginContentRequirement> result)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is { } plugin)
            {
                Add(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, true, result);
            }
        }
    }

    private static void Add(
        string pluginId,
        string typeId,
        int schemaVersion,
        bool inline,
        Dictionary<string, PluginContentRequirement> result)
    {
        var key = $"{pluginId}:{typeId}:{inline}";
        if (!result.TryGetValue(key, out var current) || schemaVersion > current.SchemaVersion)
        {
            result[key] = new PluginContentRequirement(pluginId, typeId, schemaVersion, inline);
        }
    }
}
