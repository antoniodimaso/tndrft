using System.Collections.Immutable;
using System.Text.Json.Nodes;
using tndrft.Kernel;
using tndrft.Domain.Styling;

namespace tndrft.Avalonia.Editor;

internal static class TiptapStyleMapper
{
    public static JsonObject ParagraphAttributes(Guid id, string role, ParagraphStyle style, int? level)
    {
        var attributes = new JsonObject
        {
            ["blockId"] = id.ToString("D"),
            ["role"] = role,
            ["spaceBeforePt"] = style.SpaceBeforePt,
            ["spaceAfterPt"] = style.SpaceAfterPt,
            ["lineSpacing"] = style.LineSpacing,
            ["firstLineIndentMm"] = style.FirstLineIndentMm,
            ["leftIndentMm"] = style.LeftIndentMm,
            ["rightIndentMm"] = style.RightIndentMm
        };
        if (style.Alignment != ParagraphAlignment.Left)
            attributes["textAlign"] = ParagraphAlignmentName(style.Alignment);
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
        var textStyle = new JsonObject();
        if (!string.Equals(style.FontFamily, TextStyle.DefaultFontFamily,
                StringComparison.OrdinalIgnoreCase))
            textStyle["fontFamily"] = style.FontFamily;
        if (Math.Abs(style.FontSizePt - TextStyle.DefaultFontSizePt) > 0.001)
            textStyle["fontSize"] = style.FontSizePt;
        if (!string.Equals(ToArgbColor(ToCssColor(style.ForegroundHex)), "#FF000000",
                StringComparison.OrdinalIgnoreCase))
            textStyle["color"] = ToCssColor(style.ForegroundHex);
        if (textStyle.Count != 0)
        {
            marks.Add(new JsonObject
            {
                ["type"] = "textStyle",
                ["attrs"] = textStyle
            });
        }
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
        => ParseTextStyle(marks, out _);

    public static TextStyle ParseTextStyle(JsonArray? marks, out ImmutableArray<PluginInlineMark> pluginMarks)
    {
        var bold = false; var italic = false; var underline = false; var strike = false;
        var code = false;
        var superscript = false; var subscript = false;
        var fontFamily = TextStyle.DefaultFontFamily; var fontSize = TextStyle.DefaultFontSizePt;
        var foreground = "#FF000000"; string? highlight = null;
        if (marks is null)
        {
            pluginMarks = [];
            return TextStyle.Default;
        }
        var annotations = ImmutableArray.CreateBuilder<PluginInlineMark>();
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
                case "pluginMark":
                    annotations.Add(ParsePluginMark(attrs));
                    break;
                default:
                    throw new InvalidDataException($"Unsupported editor text mark '{type ?? "<missing>"}'.");
            }
        }
        pluginMarks = annotations.ToImmutable();
        return TextStyle.Create(
            fontFamily, fontSize, foreground, highlight, bold, italic, underline,
            strike, code, superscript, subscript);
    }

    public static JsonObject ToPluginMark(PluginInlineMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return new JsonObject
        {
            ["type"] = "pluginMark",
            ["attrs"] = new JsonObject
            {
                ["annotationId"] = mark.Id.ToString("D"),
                ["pluginId"] = mark.PluginId,
                ["typeId"] = mark.TypeId,
                ["schemaVersion"] = mark.SchemaVersion,
                ["data"] = mark.Payload.ToJsonObject()
            }
        };
    }

    private static PluginInlineMark ParsePluginMark(JsonObject? attrs)
    {
        if (attrs is null
            || !Guid.TryParse(attrs["annotationId"]?.GetValue<string>(), out var id)
            || id == Guid.Empty)
            throw new InvalidDataException("A plug-in annotation has an invalid identifier.");
        var pluginId = attrs["pluginId"]?.GetValue<string>();
        var typeId = attrs["typeId"]?.GetValue<string>();
        var schemaVersion = attrs["schemaVersion"]?.GetValue<int?>() ?? 0;
        if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(typeId) || schemaVersion < 1)
            throw new InvalidDataException("A plug-in annotation has invalid identity metadata.");
        if (attrs["data"] is not JsonObject data)
            throw new InvalidDataException("A plug-in annotation has no JSON payload.");
        return PluginInlineMark.Create(id, pluginId, typeId, schemaVersion, PluginPayload.FromJsonObject(data));
    }

    public static ParagraphStyle ParseParagraphStyle(JsonObject? attrs)
        => ParagraphStyle.Create(
            ParseParagraphAlignment(attrs?["textAlign"]?.GetValue<string>()),
            NonNegative(attrs?["spaceBeforePt"]?.GetValue<double?>()),
            NonNegative(attrs?["spaceAfterPt"]?.GetValue<double?>(), 6),
            Positive(attrs?["lineSpacing"]?.GetValue<double?>(), 1.15),
            attrs?["firstLineIndentMm"]?.GetValue<double?>() ?? 0,
            NonNegative(attrs?["leftIndentMm"]?.GetValue<double?>()),
            NonNegative(attrs?["rightIndentMm"]?.GetValue<double?>()));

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
