using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Infrastructure.Storage;

internal static class MerdDocumentMigrator
{
    public static MerdDocument Migrate(MerdDocument document, int sourceVersion)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (sourceVersion is < 1 or > MerdDocument.CurrentFormatVersion)
        {
            throw new InvalidDataException($"Unsupported MERD format version {sourceVersion}.");
        }

        for (var version = sourceVersion; version < MerdDocument.CurrentFormatVersion; version++)
        {
            document = version switch
            {
                1 => MigrateFrom1To2(document),
                2 => MigrateFrom2To3(document),
                3 => MigrateFrom3To4(document),
                4 => MigrateFrom4To5(document),
                5 => MigrateFrom5To6(document),
                6 => MigrateFrom6To7(document),
                7 => MigrateFrom7To8(document),
                8 => MigrateFrom8To9(document),
                _ => throw new InvalidDataException($"Missing migration from MERD format version {version}.")
            };
        }

        Normalize(document);
        document.FormatVersion = MerdDocument.CurrentFormatVersion;
        return document;
    }

    private static MerdDocument MigrateFrom1To2(MerdDocument document)
    {
        document.Settings ??= new DocumentSettings();
        return document;
    }

    private static MerdDocument MigrateFrom2To3(MerdDocument document)
        => document;

    private static MerdDocument MigrateFrom3To4(MerdDocument document)
    {
        Normalize(document);
        return document;
    }

    private static MerdDocument MigrateFrom4To5(MerdDocument document)
    {
        document.PluginStates ??= [];
        if (document.ExtensionData?.Remove("lectern", out var legacyLectern) == true
            && legacyLectern.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            var data = JsonNode.Parse(legacyLectern.GetRawText()) as JsonObject ?? [];
            document.PluginStates.Add(new PluginDocumentState
            {
                PluginId = "antoniodim.merd.lectern",
                TypeId = "state",
                SchemaVersion = 1,
                Data = data
            });
        }
        return document;
    }

    private static MerdDocument MigrateFrom5To6(MerdDocument document)
    {
        SanitizeLecternState(document);
        return document;
    }

    private static MerdDocument MigrateFrom6To7(MerdDocument document)
    {
        foreach (var state in document.PluginStates)
        {
            state.AssetIds ??= [];
            foreach (var id in CollectLegacyAssetIds(state.Data))
            {
                if (!state.AssetIds.Contains(id)) state.AssetIds.Add(id);
            }
        }
        return document;
    }

    private static MerdDocument MigrateFrom7To8(MerdDocument document)
    {
        Normalize(document);
        return document;
    }

    private static MerdDocument MigrateFrom8To9(MerdDocument document)
    {
        // v9 changes package asset addressing. The logical document shape is
        // unchanged here; native content is projected by the plug-in boundary
        // before the converted package is written.
        return document;
    }

    private static void Normalize(MerdDocument document)
    {
        document.Settings ??= new DocumentSettings();
        document.PluginStates ??= [];
        document.PluginStates = document.PluginStates.OfType<PluginDocumentState>().ToList();
        foreach (var state in document.PluginStates)
        {
            state.Data ??= [];
            state.AssetIds ??= [];
            state.AssetIds = state.AssetIds.Where(id => id != Guid.Empty).Distinct().Order().ToList();
            state.SchemaVersion = Math.Max(1, state.SchemaVersion);
        }
        SanitizeLecternState(document);
        document.PluginStates = document.PluginStates
            .OrderBy(state => state.PluginId, StringComparer.Ordinal)
            .ThenBy(state => state.TypeId, StringComparer.Ordinal)
            .ToList();
        document.Nodes = document.Nodes?.OfType<DocumentNode>().ToList() ?? [];
        NormalizeNodes(document.Nodes);
    }

    private static void SanitizeLecternState(MerdDocument document)
    {
        foreach (var state in document.PluginStates.Where(state =>
                     string.Equals(state.PluginId, "antoniodim.merd.lectern", StringComparison.Ordinal)
                     && string.Equals(state.TypeId, "state", StringComparison.Ordinal)))
        {
            state.Data.Remove("pdfPath");
            if (state.SchemaVersion == 1)
            {
                state.SchemaVersion = 2;
            }
        }
    }

    private static void NormalizeNodes(IEnumerable<DocumentNode> nodes)
    {
        foreach (var node in nodes)
        {
            node.Children = node.Children?.OfType<DocumentNode>().ToList() ?? [];
            if (node.Page is { } page)
            {
                page.Settings ??= new PageSettings();
                page.Blocks = page.Blocks?.OfType<DocumentBlock>().ToList() ?? [];
                NormalizeBlocks(page.Blocks);
                if (page.Blocks.Count == 0)
                {
                    page.Blocks.Add(ParagraphBlock.FromText(string.Empty));
                }
            }
            NormalizeNodes(node.Children);
        }
    }

    private static void NormalizeBlocks(IEnumerable<DocumentBlock> blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case ParagraphBlock paragraph:
                    paragraph.Style ??= new MERD.Domain.Styling.ParagraphStyle();
                    paragraph.Runs = paragraph.Runs?.OfType<InlineRun>().ToList() ?? [];
                    if (paragraph.Runs.Count == 0) paragraph.Runs.Add(new InlineRun());
                    foreach (var run in paragraph.Runs)
                    {
                        run.Style ??= new MERD.Domain.Styling.TextStyle();
                        NormalizeInline(run.PluginContent);
                    }
                    break;
                case ListBlock list:
                    list.Items = list.Items?.OfType<ListItemContent>().ToList() ?? [];
                    foreach (var item in list.Items)
                    {
                        if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();
                        item.Style ??= new MERD.Domain.Styling.ParagraphStyle();
                        item.Runs = item.Runs?.OfType<InlineRun>().ToList() ?? [];
                        if (item.Runs.Count == 0) item.Runs.Add(new InlineRun());
                        foreach (var run in item.Runs)
                        {
                            run.Style ??= new MERD.Domain.Styling.TextStyle();
                            NormalizeInline(run.PluginContent);
                        }
                    }
                    break;
                case DefinitionBlock definition:
                    definition.Blocks = definition.Blocks?.OfType<DocumentBlock>().ToList() ?? [];
                    NormalizeBlocks(definition.Blocks);
                    if (definition.Blocks.Count == 0)
                    {
                        definition.Blocks.Add(ParagraphBlock.FromText(string.Empty));
                    }
                    break;
                case PluginBlock plugin:
                    plugin.Data ??= [];
                    plugin.AssetIds ??= [];
                    plugin.SchemaVersion = Math.Max(1, plugin.SchemaVersion);
                    break;
            }
        }
    }

    private static void NormalizeInline(PluginInlineContent? plugin)
    {
        if (plugin is null) return;
        plugin.Data ??= [];
        plugin.AssetIds ??= [];
        plugin.SchemaVersion = Math.Max(1, plugin.SchemaVersion);
    }

    private static IEnumerable<Guid> CollectLegacyAssetIds(JsonNode? root)
    {
        if (root is null) yield break;
        var pending = new Stack<JsonNode>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                case JsonValue value when value.TryGetValue<string>(out var text)
                    && Guid.TryParse(text, out var id)
                    && id != Guid.Empty:
                    yield return id;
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
