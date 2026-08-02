using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;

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
}
