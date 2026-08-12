using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Infrastructure.Storage;

internal static class LegacyDictionaryContentMigrator
{
    private const string CanonicalPluginId = "antoniodim.merd.dictionary";
    private const string CanonicalTypeId = "definition";

    public static MerdDocument Migrate(MerdDocument document)
        => document with { Nodes = document.Nodes.Select(MigrateNode).ToImmutableArray() };

    private static DocumentNode MigrateNode(DocumentNode node)
        => node with
        {
            Children = node.Children.Select(MigrateNode).ToImmutableArray(),
            Page = node.Page is null ? null : node.Page with
            {
                Blocks = node.Page.Blocks.Select(MigrateBlock).ToImmutableArray()
            }
        };

    private static DocumentBlock MigrateBlock(DocumentBlock value)
    {
        if (value is not PluginBlock block || !LooksLikeDefinition(block)) return value;
        var data = block.Data.ToJsonObject();
        var term = data["term"]?.GetValue<string>() ?? block.Fallback?.Label;
        if (!string.IsNullOrWhiteSpace(term)) data["term"] = term;
        var fallback = block.Fallback ?? new PluginContentFallback { Label = term ?? "Definition" };
        if (string.IsNullOrWhiteSpace(fallback.Label)) fallback = fallback with { Label = term ?? "Definition" };
        if (data["blocks"] is JsonArray blocks)
            data["blocks"] = NormalizeBlocks(blocks, fallback.PlainText);
        if (string.IsNullOrWhiteSpace(fallback.PlainText) && data["blocks"] is JsonArray normalizedBlocks)
            fallback = fallback with { PlainText = PlainText(normalizedBlocks) };
        return block with
        {
            PluginId = CanonicalPluginId,
            TypeId = CanonicalTypeId,
            SchemaVersion = 1,
            Data = data,
            Fallback = fallback
        };
    }

    private static bool LooksLikeDefinition(PluginBlock block)
    {
        var knownPlugin = string.Equals(block.PluginId, CanonicalPluginId, StringComparison.Ordinal)
            || string.Equals(block.PluginId, "merd.dictionary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(block.PluginId, "dictionary", StringComparison.OrdinalIgnoreCase);
        var knownType = string.Equals(block.TypeId, CanonicalTypeId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(block.TypeId, "definitionBlock", StringComparison.OrdinalIgnoreCase);
        return (knownPlugin && knownType) || ((knownPlugin || knownType) && block.Data.ContainsKey("term"));
    }

    private static string PlainText(JsonArray blocks)
    {
        var lines = new List<string>();
        foreach (var item in blocks.OfType<JsonObject>())
        {
            if (item["runs"] is JsonArray runs)
            {
                var text = string.Concat(runs.OfType<JsonObject>().Select(run =>
                    run["text"]?.GetValue<string>() ?? run["pluginContent"]?["fallback"]?["plainText"]?.GetValue<string>() ?? string.Empty));
                if (!string.IsNullOrWhiteSpace(text)) lines.Add(text);
            }
            else if (item["fallback"]?["plainText"]?.GetValue<string>() is { } fallback && !string.IsNullOrWhiteSpace(fallback)) lines.Add(fallback);
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static JsonArray NormalizeBlocks(JsonArray source, string? fallbackText)
    {
        var result = new JsonArray();
        var placeholders = new List<Guid>();
        foreach (var value in source.OfType<JsonObject>())
        {
            if (IsPlaceholder(value))
            {
                if (Guid.TryParse(value["id"]?.GetValue<string>(), out var id) && id != Guid.Empty)
                    placeholders.Add(id);
                continue;
            }

            result.Add(NormalizeBlock(value));
        }

        if (result.Count == 0 && !string.IsNullOrWhiteSpace(fallbackText))
        {
            var lines = fallbackText.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                var paragraphId = index < placeholders.Count ? placeholders[index] : Guid.NewGuid();
                result.Add(new JsonObject
                {
                    ["type"] = "paragraph",
                    ["id"] = paragraphId.ToString("D"),
                    ["role"] = "Normal",
                    ["runs"] = new JsonArray(new JsonObject
                    {
                        ["id"] = Guid.NewGuid().ToString("D"),
                        ["text"] = lines[index]
                    })
                });
            }
        }

        return result;
    }

    private static bool IsPlaceholder(JsonObject value)
        => value["$type"] is null
            && value["type"] is null
            && value["text"] is null
            && value["runs"] is null
            && value["items"] is null
            && value["data"] is null;

    private static JsonObject NormalizeBlock(JsonObject source)
    {
        var value = source.DeepClone().AsObject();
        var type = value["type"]?.GetValue<string>()
            ?? value["$type"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(type))
        {
            value["type"] = type.Equals("text", StringComparison.OrdinalIgnoreCase)
                ? "paragraph"
                : type;
        }
        value.Remove("$type");
        value.Remove("kind");

        if (string.Equals(value["type"]?.GetValue<string>(), "paragraph", StringComparison.OrdinalIgnoreCase))
        {
            NormalizeEnum(value, "role", ["Normal", "Title", "Heading1", "Heading2", "Heading3", "Quote", "Code", "Caption"]);
            NormalizeParagraphStyle(value["style"] as JsonObject);
            NormalizeRuns(value["runs"] as JsonArray);
        }
        else if (string.Equals(value["type"]?.GetValue<string>(), "list", StringComparison.OrdinalIgnoreCase))
        {
            if (value["items"] is JsonArray items)
            {
                foreach (var item in items.OfType<JsonObject>())
                {
                    NormalizeParagraphStyle(item["style"] as JsonObject);
                    NormalizeRuns(item["runs"] as JsonArray);
                }
            }
        }
        else if (string.Equals(value["type"]?.GetValue<string>(), "plugin", StringComparison.OrdinalIgnoreCase))
        {
            if (value["data"] is JsonObject data
                && data["blocks"] is JsonArray nestedBlocks)
            {
                var nestedFallback = value["fallback"]?["plainText"]?.GetValue<string>();
                data["blocks"] = NormalizeBlocks(nestedBlocks, nestedFallback);
            }
        }

        return value;
    }

    private static void NormalizeRuns(JsonArray? runs)
    {
        if (runs is null) return;
        foreach (var run in runs.OfType<JsonObject>())
        {
            if (run["pluginContent"] is JsonObject plugin)
                NormalizePluginContent(plugin);
        }
    }

    private static void NormalizePluginContent(JsonObject plugin)
    {
        if (plugin["data"] is JsonObject data && data["blocks"] is JsonArray blocks)
        {
            var fallback = plugin["fallback"]?["plainText"]?.GetValue<string>();
            data["blocks"] = NormalizeBlocks(blocks, fallback);
        }
    }

    private static void NormalizeParagraphStyle(JsonObject? style)
    {
        if (style is null) return;
        NormalizeEnum(style, "alignment", ["Left", "Center", "Right", "Justify"]);
    }

    private static void NormalizeEnum(JsonObject value, string name, IReadOnlyList<string> names)
    {
        if (value[name] is JsonValue raw && raw.TryGetValue<int>(out var numeric))
        {
            value[name] = numeric >= 0 && numeric < names.Count ? names[numeric] : names[0];
        }
    }
}
