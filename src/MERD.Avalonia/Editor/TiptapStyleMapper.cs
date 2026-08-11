using System.Text.Json.Nodes;
using MERD.Domain.Styling;

namespace MERD.Avalonia.Editor;

internal static class TiptapStyleMapper
{
    public static JsonObject ParagraphAttributes(Guid id, string role, ParagraphStyle style, int? level)
    {
        var attributes = new JsonObject
        {
            ["blockId"] = id.ToString("D"),
            ["role"] = role,
            ["textAlign"] = ParagraphAlignmentName(style.Alignment),
            ["spaceBeforePt"] = style.SpaceBeforePt,
            ["spaceAfterPt"] = style.SpaceAfterPt,
            ["lineSpacing"] = style.LineSpacing,
            ["firstLineIndentMm"] = style.FirstLineIndentMm,
            ["leftIndentMm"] = style.LeftIndentMm,
            ["rightIndentMm"] = style.RightIndentMm
        };
        if (level is not null) attributes["level"] = level.Value;
        return attributes;
    }

    public static JsonArray ToMarks(TextStyle style)
    {
        var marks = new JsonArray();
        if (style.Bold) marks.Add(Mark("bold"));
        if (style.Italic) marks.Add(Mark("italic"));
        if (style.Underline) marks.Add(Mark("underline"));
        if (style.Strikethrough) marks.Add(Mark("strike"));
        if (style.Code) marks.Add(Mark("code"));
        if (style.Superscript) marks.Add(Mark("superscript"));
        if (style.Subscript) marks.Add(Mark("subscript"));
        marks.Add(new JsonObject
        {
            ["type"] = "textStyle",
            ["attrs"] = new JsonObject
            {
                ["fontFamily"] = style.FontFamily,
                ["fontSize"] = style.FontSizePt,
                ["color"] = ToCssColor(style.ForegroundHex)
            }
        });
        if (!string.IsNullOrWhiteSpace(style.HighlightHex))
        {
            marks.Add(new JsonObject
            {
                ["type"] = "highlight",
                ["attrs"] = new JsonObject { ["color"] = ToCssColor(style.HighlightHex) }
            });
        }
        return marks;
    }

    public static TextStyle ParseTextStyle(JsonArray? marks)
    {
        var bold = false; var italic = false; var underline = false; var strike = false;
        var code = false;
        var superscript = false; var subscript = false;
        var fontFamily = TextStyle.DefaultFontFamily; var fontSize = TextStyle.DefaultFontSizePt;
        var foreground = "#FF000000"; string? highlight = null;
        if (marks is null) return new TextStyle();
        for (var index = 0; index < marks.Count; index++)
        {
            if (marks[index] is not JsonObject mark)
                throw new InvalidDataException($"Editor text mark {index + 1} is invalid.");
            var type = mark["type"]?.GetValue<string>();
            var attrs = mark["attrs"] as JsonObject;
            switch (type)
            {
                case "bold": bold = true; break;
                case "italic": italic = true; break;
                case "underline": underline = true; break;
                case "strike": strike = true; break;
                case "code": code = true; break;
                case "superscript": superscript = true; break;
                case "subscript": subscript = true; break;
                case "textStyle":
                    fontFamily = attrs?["fontFamily"]?.GetValue<string>() ?? fontFamily;
                    fontSize = Positive(attrs?["fontSize"]?.GetValue<double?>(), fontSize);
                    foreground = ToArgbColor(attrs?["color"]?.GetValue<string>());
                    break;
                case "highlight":
                    highlight = ToArgbColor(attrs?["color"]?.GetValue<string>());
                    break;
                default:
                    throw new InvalidDataException($"Unsupported editor text mark '{type ?? "<missing>"}'.");
            }
        }
        return new TextStyle
        {
            Bold = bold, Italic = italic, Underline = underline, Strikethrough = strike,
            Code = code,
            Superscript = superscript, Subscript = subscript, FontFamily = fontFamily,
            FontSizePt = fontSize, ForegroundHex = foreground, HighlightHex = highlight
        };
    }

    public static ParagraphStyle ParseParagraphStyle(JsonObject? attrs) => new()
    {
        Alignment = ParseParagraphAlignment(attrs?["textAlign"]?.GetValue<string>()),
        SpaceBeforePt = NonNegative(attrs?["spaceBeforePt"]?.GetValue<double?>()),
        SpaceAfterPt = NonNegative(attrs?["spaceAfterPt"]?.GetValue<double?>(), 6),
        LineSpacing = Positive(attrs?["lineSpacing"]?.GetValue<double?>(), 1.15),
        FirstLineIndentMm = attrs?["firstLineIndentMm"]?.GetValue<double?>() ?? 0,
        LeftIndentMm = NonNegative(attrs?["leftIndentMm"]?.GetValue<double?>()),
        RightIndentMm = NonNegative(attrs?["rightIndentMm"]?.GetValue<double?>())
    };

    public static double Positive(double? value, double fallback)
        => value is > 0 and < 10_000 ? value.Value : fallback;

    public static string ToCssColor(string? argb)
    {
        if (string.IsNullOrWhiteSpace(argb)) return "#000000";
        var value = argb.Trim();
        if (value.Length == 9 && value[0] == '#') return "#" + value[3..];
        if (value.Length == 7 && value[0] == '#') return value;
        return "#000000";
    }

    public static string ToArgbColor(string? css)
    {
        if (string.IsNullOrWhiteSpace(css)) return "#FF000000";
        var value = css.Trim();
        if (value.Length == 9 && value[0] == '#') return value.ToUpperInvariant();
        if (value.Length == 7 && value[0] == '#') return ("#FF" + value[1..]).ToUpperInvariant();
        return "#FF000000";
    }

    private static JsonObject Mark(string type) => new() { ["type"] = type };

    private static double NonNegative(double? value, double fallback = 0)
        => value is >= 0 and < 10_000 ? value.Value : fallback;

    private static string ParagraphAlignmentName(ParagraphAlignment alignment) => alignment switch
    {
        ParagraphAlignment.Center => "center",
        ParagraphAlignment.Right => "right",
        ParagraphAlignment.Justify => "justify",
        _ => "left"
    };

    private static ParagraphAlignment ParseParagraphAlignment(string? alignment) => alignment?.ToLowerInvariant() switch
    {
        "center" => ParagraphAlignment.Center,
        "right" => ParagraphAlignment.Right,
        "justify" => ParagraphAlignment.Justify,
        _ => ParagraphAlignment.Left
    };
}
