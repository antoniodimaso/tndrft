using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Infrastructure.Storage;

/// <summary>
/// One-way compatibility bridge for dictionary content written by the short-lived
/// generic-content format. It is intentionally isolated from the normal domain
/// model so it can be removed after the user's archives have been converted.
/// </summary>
internal static class LegacyDictionaryContentMigrator
{
    private const string CanonicalPluginId = "antoniodim.merd.dictionary";
    private const string CanonicalTypeId = "definition";

    public static int Migrate(MerdDocument document)
    {
        var changed = 0;
        foreach (var page in document.Traverse().Where(node => node.Page is not null).Select(node => node.Page!))
        {
            foreach (var block in page.Blocks.OfType<PluginBlock>())
            {
                if (!LooksLikeDefinition(block)) continue;
                if (!string.Equals(block.PluginId, CanonicalPluginId, StringComparison.Ordinal)
                    || !string.Equals(block.TypeId, CanonicalTypeId, StringComparison.Ordinal))
                {
                    block.PluginId = CanonicalPluginId;
                    block.TypeId = CanonicalTypeId;
                    block.SchemaVersion = 1;
                    changed++;
                }

                var term = ReadString(block.Data, "term") ?? block.Fallback?.Label;
                if (!string.IsNullOrWhiteSpace(term) && !string.Equals(block.Data["term"]?.GetValue<string>(), term, StringComparison.Ordinal))
                {
                    block.Data["term"] = term;
                    changed++;
                }

                if (block.Fallback is null)
                {
                    block.Fallback = new PluginContentFallback { Label = term ?? "Definition" };
                    changed++;
                }
                else if (string.IsNullOrWhiteSpace(block.Fallback.Label))
                {
                    block.Fallback.Label = term ?? "Definition";
                    changed++;
                }

                if (string.IsNullOrWhiteSpace(block.Fallback.PlainText)
                    && block.Data["blocks"] is JsonArray nestedBlocks)
                {
                    block.Fallback.PlainText = PlainText(nestedBlocks);
                    changed++;
                }
            }
        }
        return changed;
    }

    private static bool LooksLikeDefinition(PluginBlock block)
    {
        var knownPlugin = string.Equals(block.PluginId, CanonicalPluginId, StringComparison.Ordinal)
            || string.Equals(block.PluginId, "merd.dictionary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(block.PluginId, "dictionary", StringComparison.OrdinalIgnoreCase);
        var knownType = string.Equals(block.TypeId, CanonicalTypeId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(block.TypeId, "definitionBlock", StringComparison.OrdinalIgnoreCase);
        return (knownPlugin && knownType)
            || (knownPlugin && block.Data.ContainsKey("term"))
            || (knownType && block.Data.ContainsKey("term"));
    }

    private static string? ReadString(JsonObject data, string name)
        => data[name]?.GetValue<string>();

    private static string PlainText(JsonArray blocks)
    {
        var lines = new List<string>();
        foreach (var item in blocks.OfType<JsonObject>())
        {
            if (item["runs"] is JsonArray runs)
            {
                var text = string.Concat(runs.OfType<JsonObject>().Select(run =>
                    run["text"]?.GetValue<string>()
                    ?? run["pluginContent"]?["fallback"]?["plainText"]?.GetValue<string>()
                    ?? string.Empty));
                if (!string.IsNullOrWhiteSpace(text)) lines.Add(text);
            }
            else if (item["fallback"]?["plainText"]?.GetValue<string>() is { } fallback
                     && !string.IsNullOrWhiteSpace(fallback))
            {
                lines.Add(fallback);
            }
        }
        return string.Join(Environment.NewLine, lines);
    }
}
