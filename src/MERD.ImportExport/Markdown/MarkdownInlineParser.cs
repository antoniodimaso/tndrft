using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.ImportExport.Markdown;

internal static class MarkdownInlineParser
{
    public static List<InlineRun> Parse(string text)
    {
        var result = new List<InlineRun>();
        var index = 0;
        var buffer = new System.Text.StringBuilder();
        var style = new TextStyle();

        void Flush()
        {
            if (buffer.Length == 0)
            {
                return;
            }

            result.Add(new InlineRun { Text = buffer.ToString(), Style = style.Clone() });
            buffer.Clear();
        }

        while (index < text.Length)
        {
            if (Matches(text, index, "**") || Matches(text, index, "__"))
            {
                Flush();
                style = style.WithBold(!style.Bold);
                index += 2;
                continue;
            }

            if (text[index] is '*' or '_')
            {
                Flush();
                style = style.WithItalic(!style.Italic);
                index++;
                continue;
            }

            if (Matches(text, index, "~~"))
            {
                Flush();
                style = style.WithStrikethrough(!style.Strikethrough);
                index += 2;
                continue;
            }

            if (text[index] == '$' && (index + 1 >= text.Length || text[index + 1] != '$'))
            {
                var end = FindClosingDollar(text, index + 1);
                if (end > index + 1)
                {
                    Flush();
                    result.Add(BuiltInPluginContent.InlineMath(text[(index + 1)..end].Trim(), style.Clone()));
                    index = end + 1;
                    continue;
                }
            }

            if (text[index] == '`')
            {
                Flush();
                var end = text.IndexOf('`', index + 1);
                if (end >= 0)
                {
                    result.Add(new InlineRun
                    {
                        Text = text[(index + 1)..end],
                        Style = new TextStyle
                        {
                        FontFamily = "Cascadia Mono",
                        FontSizePt = TextStyle.DefaultFontSizePt,
                        ForegroundHex = "#FF202020",
                        HighlightHex = "#FFF0F0F0",
                        Code = true
                        }
                    });
                    index = end + 1;
                    continue;
                }
            }

            if (text[index] == '\\' && index + 1 < text.Length)
            {
                index++;
                buffer.Append(text[index]);
                index++;
                continue;
            }

            buffer.Append(text[index]);
            index++;
        }

        Flush();
        return result.Count == 0 ? [new InlineRun()] : result;
    }

    public static string ToMarkdown(IEnumerable<InlineRun> runs)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var run in runs)
        {
            if (run.PluginContent is { } plugin)
            {
                if (string.Equals(plugin.PluginId, BuiltInPluginContent.MathPluginId, StringComparison.Ordinal)
                    && string.Equals(plugin.TypeId, "formula", StringComparison.Ordinal))
                {
                    var latex = plugin.Data["latex"]?.GetValue<string>() ?? string.Empty;
                    builder.Append('$').Append(latex.Replace("$", @"\$", StringComparison.Ordinal)).Append('$');
                    continue;
                }
                builder.Append(MarkdownEscaping.Text(plugin.Fallback?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]"));
                continue;
            }

            var value = MarkdownEscaping.Text(run.Text);
            if (run.Style.Code)
            {
                builder.Append('`').Append(value.Replace("`", "\\`", StringComparison.Ordinal)).Append('`');
                continue;
            }
            if (run.Style.Strikethrough)
            {
                value = $"~~{value}~~";
            }
            if (run.Style.Italic)
            {
                value = $"*{value}*";
            }
            if (run.Style.Bold)
            {
                value = $"**{value}**";
            }
            builder.Append(value);
        }
        return builder.ToString();
    }

    private static int FindClosingDollar(string text, int start)
    {
        for (var index = start; index < text.Length; index++)
        {
            if (text[index] != '$')
            {
                continue;
            }

            var backslashes = 0;
            for (var cursor = index - 1; cursor >= 0 && text[cursor] == '\\'; cursor--)
            {
                backslashes++;
            }
            if (backslashes % 2 == 0)
            {
                return index;
            }
        }
        return -1;
    }

    private static bool Matches(string text, int index, string token)
        => index + token.Length <= text.Length && text.AsSpan(index, token.Length).SequenceEqual(token);

}
