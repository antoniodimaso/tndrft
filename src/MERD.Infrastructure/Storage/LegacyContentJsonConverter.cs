using System.Text.Json.Nodes;

namespace MERD.Infrastructure.Storage;

internal static class LegacyContentJsonConverter
{
    public static void Convert(JsonObject document)
    {
        if (document["nodes"] is JsonArray nodes)
            foreach (var node in nodes.OfType<JsonObject>()) ConvertNode(node);
    }

    private static void ConvertNode(JsonObject node)
    {
        if (node["page"]?["blocks"] is JsonArray blocks) ConvertBlocks(blocks);
        if (node["children"] is JsonArray children)
            foreach (var child in children.OfType<JsonObject>()) ConvertNode(child);
    }

    private static void ConvertBlocks(JsonArray blocks)
    {
        for (var index = 0; index < blocks.Count; index++)
        {
            if (blocks[index] is not JsonObject block) continue;
            var type = block["$type"]?.GetValue<string>();
            if (type == "paragraph" && IsCodeRole(block["role"]))
            {
                blocks[index] = ConvertCode(block);
                continue;
            }
            var converted = type switch
            {
                "math" => ConvertPluginBlock(block, "antoniodim.merd.math", "formula", "Math Formula", "latex"),
                "image" => ConvertImage(block),
                "drawing" => ConvertPluginBlock(block, "antoniodim.merd.media", "canvas", "Canvas"),
                "definition" => ConvertDefinition(block),
                _ => block
            };
            if (!ReferenceEquals(converted, block)) blocks[index] = converted;
            ConvertCoreChildren(converted);
        }
    }

    private static bool IsCodeRole(JsonNode? role)
    {
        if (role is null) return false;
        if (role.GetValueKind() == System.Text.Json.JsonValueKind.String)
            return string.Equals(role.GetValue<string>(), "Code", StringComparison.OrdinalIgnoreCase);
        return role.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && role.GetValue<int>() == 6;
    }

    private static void ConvertCoreChildren(JsonObject block)
    {
        if (block["runs"] is JsonArray runs) ConvertRuns(runs);
        if (block["items"] is JsonArray items)
            foreach (var item in items.OfType<JsonObject>())
                if (item["runs"] is JsonArray itemRuns) ConvertRuns(itemRuns);
    }

    private static void ConvertRuns(JsonArray runs)
    {
        foreach (var run in runs.OfType<JsonObject>())
        {
            var latex = run["mathLatex"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(latex)) continue;
            run.Remove("mathLatex");
            run["text"] = string.Empty;
            run["pluginContent"] = new JsonObject
            {
                ["pluginId"] = "antoniodim.merd.math",
                ["typeId"] = "formula",
                ["schemaVersion"] = 1,
                ["data"] = new JsonObject { ["latex"] = latex },
                ["assetIds"] = new JsonArray(),
                ["fallback"] = new JsonObject { ["label"] = "Inline Math", ["plainText"] = $"${latex}$" }
            };
        }
    }

    private static JsonObject ConvertImage(JsonObject source)
    {
        var result = ConvertPluginBlock(source, "antoniodim.merd.media", "image", "Image", "caption", "altText");
        var assetId = source["assetId"]?.GetValue<string>();
        result["assetIds"] = Guid.TryParse(assetId, out var id)
            ? new JsonArray(id.ToString("D"))
            : new JsonArray();
        var data = result["data"]!.AsObject();
        data["alt"] = data["altText"]?.DeepClone();
        data.Remove("altText");
        return result;
    }

    private static JsonObject ConvertDefinition(JsonObject source)
    {
        if (source["blocks"] is JsonArray nested) ConvertBlocks(nested);
        var result = ConvertPluginBlock(source, "antoniodim.merd.dictionary", "definition", "Definition", "term");
        result["data"]!["blocks"] = source["blocks"]?.DeepClone() ?? new JsonArray();
        result["fallback"]!["label"] = source["term"]?.DeepClone() ?? "Definition";
        return result;
    }

    private static JsonObject ConvertCode(JsonObject source)
    {
        if (source["runs"] is JsonArray runs) ConvertRuns(runs);
        var text = string.Concat((source["runs"] as JsonArray)?.OfType<JsonObject>()
            .Select(run => run["text"]?.GetValue<string>() ?? run["pluginContent"]?["fallback"]?["plainText"]?.GetValue<string>() ?? string.Empty)
            ?? []);
        return new JsonObject
        {
            ["$type"] = "plugin",
            ["id"] = source["id"]?.DeepClone(),
            ["pluginId"] = "antoniodim.merd.code",
            ["typeId"] = "code",
            ["schemaVersion"] = 1,
            ["data"] = new JsonObject { ["text"] = text, ["style"] = source["style"]?.DeepClone() },
            ["assetIds"] = new JsonArray(),
            ["fallback"] = new JsonObject { ["label"] = "Code Block", ["plainText"] = text }
        };
    }

    private static JsonObject ConvertPluginBlock(
        JsonObject source,
        string pluginId,
        string typeId,
        string label,
        params string[] fallbackProperties)
    {
        var data = new JsonObject();
        foreach (var property in source)
            if (property.Key is not "$type" and not "id") data[property.Key] = property.Value?.DeepClone();
        var plainText = fallbackProperties
            .Select(name => source[name]?.GetValue<string>())
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return new JsonObject
        {
            ["$type"] = "plugin",
            ["id"] = source["id"]?.DeepClone(),
            ["pluginId"] = pluginId,
            ["typeId"] = typeId,
            ["schemaVersion"] = 1,
            ["data"] = data,
            ["assetIds"] = new JsonArray(),
            ["fallback"] = new JsonObject { ["label"] = label, ["plainText"] = plainText }
        };
    }
}
