using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Extensibility.Contributions;

namespace MERD.Avalonia.PluginAdapters.Dictionary;

internal static class DefinitionContentAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static JsonObject ToEditor(PluginBlock block, IMerdEditorMappingContext context)
    {
        var content = new JsonArray();
        foreach (var child in ReadBlocks(block.Data["blocks"] as JsonArray))
            content.Add(context.ToEditorNode(child));
        if (content.Count == 0) content.Add(context.ToEditorNode(ParagraphBlock.FromText(string.Empty)));
        return new JsonObject
        {
            ["type"] = "definitionBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["term"] = block.Data["term"]?.GetValue<string>() ?? block.Fallback?.Label ?? "Definition"
            },
            ["content"] = content
        };
    }

    public static PluginBlock FromEditor(JsonObject node, IMerdEditorMappingContext context)
    {
        var attrs = node["attrs"] as JsonObject;
        var blocks = (node["content"] as JsonArray)?.OfType<JsonObject>()
            .Select(context.FromEditorNode).Where(block => block is not null).Select(block => block!).ToList() ?? [];
        if (blocks.Count == 0) blocks.Add(ParagraphBlock.FromText(string.Empty));
        var term = attrs?["term"]?.GetValue<string>()?.Trim() ?? "Definition";
        return new PluginBlock
        {
            Data = new JsonObject { ["term"] = term, ["blocks"] = JsonSerializer.SerializeToNode(blocks, Json) },
            Fallback = new PluginContentFallback
            {
                Label = term,
                PlainText = string.Join(Environment.NewLine, blocks.Select(BlockText))
            }
        };
    }

    private static List<DocumentBlock> ReadBlocks(JsonArray? source)
    {
        var blocks = new List<DocumentBlock>();
        foreach (var item in source?.OfType<JsonObject>() ?? [])
        {
            var type = item["$type"]?.GetValue<string>() ?? item["type"]?.GetValue<string>() ?? item["kind"]?.GetValue<string>();
            var id = Guid.TryParse(item["id"]?.GetValue<string>(), out var parsedId) ? parsedId : Guid.NewGuid();
            if (type is "paragraph" or "text")
            {
                var runs = ReadRuns(item["runs"] as JsonArray);
                if (runs.Length == 0) runs = [new InlineRun { Text = item["text"]?.GetValue<string>() ?? string.Empty }];
                blocks.Add(new ParagraphBlock { Id = id, Runs = runs });
            }
            else if (type == "list") blocks.Add(ReadList(item, id));
            else if (type == "plugin") blocks.Add(ReadPlugin(item, id));
            else if (item["text"]?.GetValue<string>() is { } text)
                blocks.Add(new ParagraphBlock { Id = id, Runs = [new InlineRun { Text = text }] });
        }
        return blocks;
    }

    private static ImmutableArray<InlineRun> ReadRuns(JsonArray? source)
        => source?.OfType<JsonObject>().Select(item => new InlineRun
        {
            Id = Guid.TryParse(item["id"]?.GetValue<string>(), out var id) ? id : Guid.NewGuid(),
            Text = item["text"]?.GetValue<string>() ?? string.Empty,
            PluginContent = ReadInlinePlugin(item["pluginContent"] as JsonObject)
        }).ToImmutableArray() ?? [];

    private static ListBlock ReadList(JsonObject item, Guid id) => new()
    {
        Id = id,
        Ordered = item["ordered"]?.GetValue<bool>() ?? false,
        StartIndex = item["startIndex"]?.GetValue<int>() ?? 1,
        Items = ((item["items"] as JsonArray)?.OfType<JsonObject>() ?? []).Select(raw => new ListItemContent
        {
            Id = Guid.TryParse(raw["id"]?.GetValue<string>(), out var itemId) ? itemId : Guid.NewGuid(),
            Runs = ReadRuns(raw["runs"] as JsonArray)
        }).ToImmutableArray()
    };

    private static PluginBlock ReadPlugin(JsonObject item, Guid id) => new()
    {
        Id = id,
        PluginId = item["pluginId"]?.GetValue<string>() ?? string.Empty,
        TypeId = item["typeId"]?.GetValue<string>() ?? string.Empty,
        SchemaVersion = item["schemaVersion"]?.GetValue<int>() ?? 1,
        Data = item["data"] as JsonObject ?? [],
        Fallback = ReadFallback(item["fallback"] as JsonObject)
    };

    private static PluginInlineContent? ReadInlinePlugin(JsonObject? item) => item is null ? null : new()
    {
        PluginId = item["pluginId"]?.GetValue<string>() ?? string.Empty,
        TypeId = item["typeId"]?.GetValue<string>() ?? string.Empty,
        SchemaVersion = item["schemaVersion"]?.GetValue<int>() ?? 1,
        Data = item["data"] as JsonObject ?? [],
        Fallback = ReadFallback(item["fallback"] as JsonObject)
    };

    private static PluginContentFallback? ReadFallback(JsonObject? item) => item is null ? null : new()
    {
        Label = item["label"]?.GetValue<string>() ?? "Plug-in content",
        PlainText = item["plainText"]?.GetValue<string>()
    };

    private static string BlockText(DocumentBlock block) => block switch
    {
        ParagraphBlock paragraph => paragraph.PlainText,
        ListBlock list => string.Join(Environment.NewLine, list.Items.Select(item => string.Concat(item.Runs.Select(run => run.Text)))),
        PluginBlock plugin => plugin.Fallback?.PlainText ?? plugin.Fallback?.Label ?? string.Empty,
        _ => string.Empty
    };
}
