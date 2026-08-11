using System.Collections.Immutable;
using System.Text.Json;
using MERD.Plugin.SDK;

namespace MERD.Plugin.Code;

internal static class CodeContentAdapter
{
    public static PluginPayload ToEditor(PluginContentValue block)
    {
        using var data = JsonDocument.Parse(block.Data.ToArray());
        var root = data.RootElement;
        var text = String(root, "text") ?? block.Fallback?.PlainText ?? string.Empty;
        var style = root.TryGetProperty("style", out var value) ? value : default;
        return Payload(new
        {
            type = "codeBlock",
            attrs = new
            {
                blockId = block.Id.ToString("D"), role = "code",
                textAlign = String(style, "alignment")?.ToLowerInvariant() ?? "left",
                spaceBeforePt = Number(style, "spaceBeforePt", 0),
                spaceAfterPt = Number(style, "spaceAfterPt", 6),
                lineSpacing = Number(style, "lineSpacing", 1.15),
                firstLineIndentMm = Number(style, "firstLineIndentMm", 0),
                leftIndentMm = Number(style, "leftIndentMm", 0),
                rightIndentMm = Number(style, "rightIndentMm", 0)
            },
            content = text.Length == 0 ? null : new[] { new { type = "text", text } }
        });
    }

    public static PluginContentValue FromEditor(PluginPayload editorNode)
    {
        using var node = JsonDocument.Parse(editorNode.ToArray());
        var root = node.RootElement;
        var attrs = root.TryGetProperty("attrs", out var attrsValue) ? attrsValue : default;
        var text = root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
            ? string.Concat(content.EnumerateArray().Select(item =>
                String(item, "type") == "hardBreak" ? Environment.NewLine : String(item, "text") ?? string.Empty))
            : string.Empty;
        var id = Guid.TryParse(String(attrs, "blockId"), out var parsed) ? parsed : Guid.NewGuid();
        var data = Payload(new
        {
            text,
            style = new
            {
                alignment = String(attrs, "textAlign") ?? "left",
                spaceBeforePt = Number(attrs, "spaceBeforePt", 0),
                spaceAfterPt = Number(attrs, "spaceAfterPt", 6),
                lineSpacing = Number(attrs, "lineSpacing", 1.15),
                firstLineIndentMm = Number(attrs, "firstLineIndentMm", 0),
                leftIndentMm = Number(attrs, "leftIndentMm", 0),
                rightIndentMm = Number(attrs, "rightIndentMm", 0)
            }
        });
        return new PluginContentValue(id, data, ImmutableArray<Guid>.Empty,
            new PluginFallback("Code Block", text));
    }

    private static PluginPayload Payload<T>(T value)
        => PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));

    private static string? String(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object
           && element.TryGetProperty(property, out var value)
           && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double Number(JsonElement element, string property, double fallback)
        => element.ValueKind == JsonValueKind.Object
           && element.TryGetProperty(property, out var value)
           && value.TryGetDouble(out var number)
           && double.IsFinite(number) ? number : fallback;
}
