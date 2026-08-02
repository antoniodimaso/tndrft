using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Extensibility.Contributions;

namespace MERD.Plugin.Dictionary;

internal static class DefinitionContentAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static PluginBlock? Project(DocumentBlock block)
    {
        if (block is not DefinitionBlock definition) return null;
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["term"] = definition.Term,
                ["blocks"] = JsonSerializer.SerializeToNode(definition.Blocks, Json)
            },
            Fallback = new PluginContentFallback
            {
                Label = definition.Term,
                PlainText = definition.PlainText
            }
        };
    }

    public static DocumentBlock Materialize(PluginBlock block)
        => new DefinitionBlock
        {
            Id = block.Id,
            Term = block.Data["term"]?.GetValue<string>() ?? block.Fallback?.Label ?? "Definition",
            Blocks = block.Data["blocks"]?.Deserialize<List<DocumentBlock>>(Json) is { Count: > 0 } blocks
                ? blocks
                : [ParagraphBlock.FromText(string.Empty)]
        };

    public static JsonObject ToEditor(PluginBlock block, IMerdEditorMappingContext context)
    {
        var content = new JsonArray();
        var blocks = block.Data["blocks"]?.Deserialize<List<DocumentBlock>>(Json) ?? [];
        foreach (var child in blocks.Where(child => child is not DefinitionBlock))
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

    public static PluginBlock FromEditor(JsonObject node, IMerdEditorMappingContext context)
    {
        var attrs = node["attrs"] as JsonObject;
        var blocks = new List<DocumentBlock>();
        foreach (var child in (node["content"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            if (context.FromEditorNode(child) is { } block && block is not DefinitionBlock)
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
        MathBlock math => math.Latex,
        ImageBlock image => image.Caption ?? image.AltText,
        _ => string.Empty
    };
}
