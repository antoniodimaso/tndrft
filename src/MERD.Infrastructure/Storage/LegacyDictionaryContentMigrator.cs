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
        if (string.IsNullOrWhiteSpace(fallback.PlainText) && data["blocks"] is JsonArray blocks)
            fallback = fallback with { PlainText = PlainText(blocks) };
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
}
