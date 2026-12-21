using System.Globalization;
using System.Text;
using System.Text.Json;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Dictionary;

public static class DictionaryContentIndex
{
    public const int MaxTermLength = 160;
    private const int MaxNestedBlocks = 10_000;

    public static PluginValidationResult Validate(PluginContentValue content)
    {
        try
        {
            using var document = content.Data.OpenDocument();
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return PluginValidationResult.Invalid("Dictionary content must be a JSON object.");

            var issues = new List<string>();
            var term = root.TryGetProperty("term", out var termValue)
                       && termValue.ValueKind == JsonValueKind.String
                ? termValue.GetString()
                : null;
            var normalized = NormalizeDisplayTerm(term);
            if (normalized.Length == 0 || normalized.Length > MaxTermLength)
                issues.Add($"Dictionary terms must contain between 1 and {MaxTermLength} characters.");
            else if (!string.Equals(term, normalized, StringComparison.Ordinal))
                issues.Add("Dictionary terms must use normalized whitespace.");

            if (!root.TryGetProperty("blocks", out var blocks)
                || blocks.ValueKind != JsonValueKind.Array
                || blocks.GetArrayLength() is < 1 or > MaxNestedBlocks)
            {
                issues.Add($"Dictionary content must contain between 1 and {MaxNestedBlocks} nested blocks.");
            }
            if (!content.AssetIds.IsDefaultOrEmpty)
                issues.Add("Dictionary definitions cannot own top-level asset references.");
            return issues.Count == 0 ? PluginValidationResult.Valid : PluginValidationResult.Invalid(issues);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return PluginValidationResult.Invalid($"Dictionary content is invalid: {exception.Message}");
        }
    }

    public static IReadOnlyList<DictionaryEntryReference> Build(PluginDocumentSnapshot document)
    {
        var result = new List<DictionaryEntryReference>();
        var order = 0;
        foreach (var node in Traverse(document.Nodes).Where(node => node.Kind == PluginDocumentNodeKind.Page))
        {
            AddPageEntries(node, result, ref order);
        }
        return result;
    }

    public static IReadOnlyList<DictionaryEntryReference> BuildPage(
        PluginDocumentNodeSnapshot page,
        int documentOrder = 0)
    {
        var result = new List<DictionaryEntryReference>();
        AddPageEntries(page, result, ref documentOrder);
        return result;
    }

    private static void AddPageEntries(
        PluginDocumentNodeSnapshot page,
        List<DictionaryEntryReference> result,
        ref int order)
    {
        foreach (var content in page.PluginContents.Where(IsDefinition))
        {
            using var json = content.Payload.OpenDocument();
            var root = json.RootElement;
            var term = root.TryGetProperty("term", out var termValue)
                ? NormalizeDisplayTerm(termValue.GetString())
                : string.Empty;
            if (term.Length == 0) continue;
            result.Add(new DictionaryEntryReference(
                content.ContentId, term, ExtractPlainText(root), page.NodeId, page.PageContentId,
                page.Title, order++));
        }
    }

    private static IEnumerable<PluginDocumentNodeSnapshot> Traverse(
        IEnumerable<PluginDocumentNodeSnapshot> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Traverse(node.Children)) yield return child;
        }
    }

    private static bool IsDefinition(PluginContentSnapshot content)
        => !content.Inline
           && string.Equals(content.PluginId, DictionaryPlugin.PluginId, StringComparison.Ordinal)
           && string.Equals(content.TypeId, "definition", StringComparison.OrdinalIgnoreCase);

    private static string ExtractPlainText(JsonElement root)
    {
        if (!root.TryGetProperty("blocks", out var blocks)) return string.Empty;
        var values = new List<string>();
        CollectText(blocks, values);
        return string.Join(" ", values.Where(value => value.Length != 0));
    }

    private static void CollectText(JsonElement element, List<string> values)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.NameEquals("text") && property.Value.ValueKind == JsonValueKind.String)
                        values.Add(property.Value.GetString()?.Trim() ?? string.Empty);
                    else CollectText(property.Value, values);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) CollectText(item, values);
                break;
        }
    }

    public static string NormalizeDisplayTerm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var character in value.Trim())
        {
            if (char.IsWhiteSpace(character)) { pendingSpace = builder.Length != 0; continue; }
            if (pendingSpace) { builder.Append(' '); pendingSpace = false; }
            builder.Append(character);
        }
        return builder.ToString();
    }

    public static string NormalizeKey(string? value)
        => NormalizeDisplayTerm(value).Normalize(NormalizationForm.FormKC).ToUpperInvariant();

    public static string GetGroupKey(string term)
    {
        foreach (var character in NormalizeDisplayTerm(term).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetter(character)) return char.ToUpperInvariant(character).ToString();
            if (char.IsDigit(character)) return "#";
        }
        return "#";
    }
}

public sealed record DictionaryEntryReference(
    Guid BlockId,
    string Term,
    string DefinitionText,
    Guid PageNodeId,
    Guid? PageContentId,
    string PageTitle,
    int DocumentOrder);
