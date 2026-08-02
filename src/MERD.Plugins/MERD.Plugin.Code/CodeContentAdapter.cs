using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.Plugin.Code;

internal static class CodeContentAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static PluginBlock? Project(DocumentBlock block)
    {
        if (block is not ParagraphBlock { Role: ParagraphRole.Code } paragraph) return null;
        var text = string.Concat(paragraph.Runs.Select(run => run.Text));
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["text"] = text,
                ["style"] = JsonSerializer.SerializeToNode(paragraph.Style, Json)
            },
            Fallback = new PluginContentFallback { Label = "Code Block", PlainText = text }
        };
    }

    public static DocumentBlock Materialize(PluginBlock block)
        => new ParagraphBlock
        {
            Id = block.Id,
            Role = ParagraphRole.Code,
            Style = block.Data["style"]?.Deserialize<ParagraphStyle>(Json) ?? new ParagraphStyle(),
            Runs = [new InlineRun
            {
                Text = block.Data["text"]?.GetValue<string>() ?? block.Fallback?.PlainText ?? string.Empty
            }]
        };

    public static JsonObject ToEditor(PluginBlock block)
    {
        var style = block.Data["style"]?.Deserialize<ParagraphStyle>(Json) ?? new ParagraphStyle();
        var text = block.Data["text"]?.GetValue<string>() ?? block.Fallback?.PlainText ?? string.Empty;
        var node = new JsonObject
        {
            ["type"] = "codeBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["role"] = "code",
                ["textAlign"] = style.Alignment.ToString().ToLowerInvariant(),
                ["spaceBeforePt"] = style.SpaceBeforePt,
                ["spaceAfterPt"] = style.SpaceAfterPt,
                ["lineSpacing"] = style.LineSpacing,
                ["firstLineIndentMm"] = style.FirstLineIndentMm,
                ["leftIndentMm"] = style.LeftIndentMm,
                ["rightIndentMm"] = style.RightIndentMm
            }
        };
        if (text.Length != 0)
        {
            node["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
        }
        return node;
    }

    public static PluginBlock FromEditor(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var text = string.Concat((node["content"] as JsonArray)?.OfType<JsonObject>()
            .Select(item => item["type"]?.GetValue<string>() == "hardBreak"
                ? Environment.NewLine
                : item["text"]?.GetValue<string>() ?? string.Empty) ?? []);
        var style = new ParagraphStyle
        {
            Alignment = Enum.TryParse<ParagraphAlignment>(attrs?["textAlign"]?.GetValue<string>(), true, out var alignment)
                ? alignment
                : ParagraphAlignment.Left,
            SpaceBeforePt = ReadDouble(attrs, "spaceBeforePt", 0),
            SpaceAfterPt = ReadDouble(attrs, "spaceAfterPt", 6),
            LineSpacing = ReadDouble(attrs, "lineSpacing", 1.15),
            FirstLineIndentMm = ReadDouble(attrs, "firstLineIndentMm", 0),
            LeftIndentMm = ReadDouble(attrs, "leftIndentMm", 0),
            RightIndentMm = ReadDouble(attrs, "rightIndentMm", 0)
        };
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["text"] = text,
                ["style"] = JsonSerializer.SerializeToNode(style, Json)
            },
            Fallback = new PluginContentFallback { Label = "Code Block", PlainText = text }
        };
    }

    private static double ReadDouble(JsonObject? data, string property, double fallback)
    {
        var value = data?[property]?.GetValue<double?>();
        return value is double number && double.IsFinite(number) ? number : fallback;
    }
}
