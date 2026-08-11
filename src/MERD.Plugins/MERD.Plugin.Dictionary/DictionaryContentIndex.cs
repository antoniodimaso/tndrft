using System.Globalization;
using System.Text;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Plugin.Dictionary;

internal static class DictionaryContentIndex
{
    public const int MaxTermLength = 160;

    public static IReadOnlyList<DictionaryEntryReference> Build(MerdDocument document)
    {
        var result = new List<DictionaryEntryReference>();
        var order = 0;
        foreach (var node in document.Traverse().Where(node => node.IsPage && node.Page is not null))
        {
            foreach (var definition in EnumerateDefinitions(node.Page!.Blocks))
            {
                var term = NormalizeDisplayTerm(definition.Term);
                if (term.Length == 0) continue;
                result.Add(new DictionaryEntryReference(
                    definition.Id, term, definition.PlainText, node.Id, node.Title, order++));
            }
        }
        return result;
    }

    public static IEnumerable<DictionaryDefinition> EnumerateDefinitions(IEnumerable<DocumentBlock> blocks)
    {
        foreach (var plugin in blocks.OfType<PluginBlock>().Where(IsDefinition))
        {
            yield return new DictionaryDefinition(
                plugin.Id,
                plugin.Data["term"]?.GetValue<string>() ?? plugin.Fallback?.Label ?? string.Empty,
                plugin.Fallback?.PlainText ?? string.Empty);
        }
    }

    private static bool IsDefinition(PluginBlock block)
    {
        var knownPlugin = string.Equals(block.PluginId, "antoniodim.merd.dictionary", StringComparison.Ordinal)
            || string.Equals(block.PluginId, "merd.dictionary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(block.PluginId, "dictionary", StringComparison.OrdinalIgnoreCase);
        var knownType = string.Equals(block.TypeId, "definition", StringComparison.OrdinalIgnoreCase)
            || string.Equals(block.TypeId, "definitionBlock", StringComparison.OrdinalIgnoreCase);
        return (knownPlugin && knownType)
            || (knownPlugin && block.Data.ContainsKey("term"));
    }

    public static string NormalizeDisplayTerm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var character in value.Trim())
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length != 0;
                continue;
            }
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

internal sealed record DictionaryDefinition(Guid Id, string Term, string PlainText);
internal sealed record DictionaryEntryReference(
    Guid BlockId,
    string Term,
    string DefinitionText,
    Guid PageNodeId,
    string PageTitle,
    int DocumentOrder);
