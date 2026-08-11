using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Immutable;
using MERD.Domain.Blocks;
using MERD.Extensibility.Contributions;

namespace MERD.Plugin.Dictionary;

internal static class DefinitionContentAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static JsonObject ToEditor(PluginBlock block, IMerdEditorMappingContext context)
    {
        var content = new JsonArray();
        var blocks = ReadBlocks(block.Data["blocks"] as JsonArray);
        foreach (var child in blocks)
        {
            content.Add(context.ToEditorNode(child));
        }
        if (content.Count == 0)
        {
            content.Add(context.ToEditorNode(ParagraphBlock.FromText(string.Empty)));
        }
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

    private static List<DocumentBlock> ReadBlocks(JsonArray? source)
    {
        var blocks = new List<DocumentBlock>();
        foreach (var item in source?.OfType<JsonObject>() ?? [])
        {
            var type = item["$type"]?.GetValue<string>()
                ?? item["type"]?.GetValue<string>()
                ?? item["kind"]?.GetValue<string>();
            var id = Guid.TryParse(item["id"]?.GetValue<string>(), out var parsedId)
                ? parsedId
                : Guid.NewGuid();

            if (string.Equals(type, "paragraph", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "text", StringComparison.OrdinalIgnoreCase))
            {
                var runs = ReadRuns(item["runs"] as JsonArray);
                if (runs.Length == 0) runs = [new InlineRun { Text = item["text"]?.GetValue<string>() ?? string.Empty }];
                var paragraph = new ParagraphBlock { Id = id, Runs = runs };
                blocks.Add(paragraph);
            }
            else if (string.Equals(type, "list", StringComparison.OrdinalIgnoreCase))
            {
                blocks.Add(ReadList(item, id));
            }
            else if (string.Equals(type, "plugin", StringComparison.OrdinalIgnoreCase))
            {
                blocks.Add(ReadPlugin(item, id));
            }
            else if (item["text"]?.GetValue<string>() is { } text)
            {
                blocks.Add(new ParagraphBlock { Id = id, Runs = [new InlineRun { Text = text }] });
            }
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

    private static ListBlock ReadList(JsonObject item, Guid id)
    {
        var items = ((item["items"] as JsonArray)?.OfType<JsonObject>() ?? []).Select(raw =>
            new ListItemContent
            {
                Id = Guid.TryParse(raw["id"]?.GetValue<string>(), out var itemId) ? itemId : Guid.NewGuid(),
                Runs = ReadRuns(raw["runs"] as JsonArray)
            }).ToImmutableArray();
        return new ListBlock
        {
            Id = id,
            Ordered = item["ordered"]?.GetValue<bool>() ?? false,
            StartIndex = item["startIndex"]?.GetValue<int>() ?? 1,
            Items = items
        };
    }

    private static PluginBlock ReadPlugin(JsonObject item, Guid id)
        => new()
        {
            Id = id,
            PluginId = item["pluginId"]?.GetValue<string>() ?? string.Empty,
            TypeId = item["typeId"]?.GetValue<string>() ?? string.Empty,
            SchemaVersion = item["schemaVersion"]?.GetValue<int>() ?? 1,
            Data = item["data"] as JsonObject ?? [],
            Fallback = ReadFallback(item["fallback"] as JsonObject)
        };

    private static PluginInlineContent? ReadInlinePlugin(JsonObject? item)
        => item is null ? null : new PluginInlineContent
        {
            PluginId = item["pluginId"]?.GetValue<string>() ?? string.Empty,
            TypeId = item["typeId"]?.GetValue<string>() ?? string.Empty,
            SchemaVersion = item["schemaVersion"]?.GetValue<int>() ?? 1,
            Data = item["data"] as JsonObject ?? [],
            Fallback = ReadFallback(item["fallback"] as JsonObject)
        };

    private static PluginContentFallback? ReadFallback(JsonObject? item)
        => item is null ? null : new PluginContentFallback
        {
            Label = item["label"]?.GetValue<string>() ?? "Plug-in content",
            PlainText = item["plainText"]?.GetValue<string>()
        };

    public static PluginBlock FromEditor(JsonObject node, IMerdEditorMappingContext context)
    {
        var attrs = node["attrs"] as JsonObject;
        var blocks = new List<DocumentBlock>();
        foreach (var child in (node["content"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            if (context.FromEditorNode(child) is { } block)
            {
                blocks.Add(block);
            }
        }
        if (blocks.Count == 0) blocks.Add(ParagraphBlock.FromText(string.Empty));
        var term = attrs?["term"]?.GetValue<string>()?.Trim() ?? "Definition";
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["term"] = term,
                ["blocks"] = JsonSerializer.SerializeToNode(blocks, Json)
            },
            Fallback = new PluginContentFallback
            {
                Label = term,
                PlainText = string.Join(Environment.NewLine, blocks.Select(BlockText))
            }
        };
    }

    private static string BlockText(DocumentBlock block) => block switch
    {
        ParagraphBlock paragraph => paragraph.PlainText,
        ListBlock list => string.Join(Environment.NewLine, list.Items.Select(item => string.Concat(item.Runs.Select(run => run.Text)))),
        PluginBlock plugin => plugin.Fallback?.PlainText ?? plugin.Fallback?.Label ?? string.Empty,
        _ => string.Empty
    };
}
