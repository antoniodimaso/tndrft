using System.Globalization;
using System.Text;
using MERD.Domain.Blocks;

namespace MERD.Domain.Documents;

public static class DocumentDictionaryIndex
{
    public const int MaxTermLength = 160;

    public static IReadOnlyList<DictionaryEntryReference> Build(MerdDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var result = new List<DictionaryEntryReference>();
        var order = 0;
        foreach (var node in document.Traverse())
        {
            if (!node.IsPage || node.Page is null)
            {
                continue;
            }

            foreach (var definition in EnumerateDefinitions(node.Page.Blocks))
            {
                var term = NormalizeDisplayTerm(definition.Term);
                if (term.Length == 0)
                {
                    continue;
                }

                result.Add(new DictionaryEntryReference(
                    definition.Id,
                    term,
                    definition.PlainText,
                    node.Id,
                    node.Title,
                    order++));
            }
        }

        return result;
    }

    public static IEnumerable<DefinitionBlock> EnumerateDefinitions(IEnumerable<DocumentBlock> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is DefinitionBlock definition)
            {
                yield return definition;
            }
        }
    }

    public static string NormalizeDisplayTerm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var character in value.Trim())
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length != 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }
            builder.Append(character);
        }

        return builder.ToString();
    }

    public static string NormalizeKey(string? value)
        => NormalizeDisplayTerm(value).Normalize(NormalizationForm.FormKC).ToUpperInvariant();

    public static string GetGroupKey(string term)
    {
        var normalized = NormalizeDisplayTerm(term).Normalize(NormalizationForm.FormD);
        foreach (var character in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetter(character))
            {
                return char.ToUpperInvariant(character).ToString();
            }

            if (char.IsDigit(character))
            {
                return "#";
            }
        }

        return "#";
    }
}
