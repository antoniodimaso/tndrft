using System.Text;

namespace tndrft.ImportExport.Markdown;

internal static class MarkdownEscaping
{
    private const string Punctuation = """!"#$%&'()*+,-./:;<=>?@[]^_`{|}~""";

    public static string Text(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character == '\\' || Punctuation.Contains(character, StringComparison.Ordinal))
            {
                builder.Append('\\');
            }
            builder.Append(character);
        }
        return builder.ToString();
    }
}
