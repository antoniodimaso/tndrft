using System.Collections.Immutable;
using System.Text.Json;
using MERD.Plugin.SDK;

namespace MERD.Plugin.Math;

internal static class MathContentAdapter
{
    public static PluginPayload ToEditorBlock(PluginContentValue block)
    {
        using var data = JsonDocument.Parse(block.Data.ToArray());
        var root = data.RootElement;
        return Payload(new
        {
            type = "mathBlock",
            attrs = new
            {
                blockId = block.Id.ToString("D"),
                latex = String(root, "latex") ?? block.Fallback?.PlainText ?? string.Empty,
                displayMode = Boolean(root, "displayMode", true),
                align = (String(root, "alignment") ?? "center").ToLowerInvariant(),
                caption = String(root, "caption")
            }
        });
    }

    public static PluginContentValue FromEditorBlock(PluginPayload editorNode)
    {
        using var node = JsonDocument.Parse(editorNode.ToArray());
        var attrs = Property(node.RootElement, "attrs");
        var latex = String(attrs, "latex") ?? string.Empty;
        var id = Guid.TryParse(String(attrs, "blockId"), out var parsed) ? parsed : Guid.NewGuid();
        return new PluginContentValue(
            id,
            Payload(new
            {
                latex,
                displayMode = Boolean(attrs, "displayMode", true),
                alignment = String(attrs, "align") ?? "center",
                caption = String(attrs, "caption")
            }),
            ImmutableArray<Guid>.Empty,
            new PluginFallback("Math Formula", latex));
    }

    public static PluginPayload ToEditorInline(PluginContentValue content)
    {
        using var data = JsonDocument.Parse(content.Data.ToArray());
        var latex = String(data.RootElement, "latex") ?? TrimFallback(content.Fallback?.PlainText);
        return Payload(new { type = "inlineMath", attrs = new { latex } });
    }

    public static PluginContentValue FromEditorInline(PluginPayload editorNode)
    {
        using var node = JsonDocument.Parse(editorNode.ToArray());
        var latex = String(Property(node.RootElement, "attrs"), "latex")?.Trim() ?? string.Empty;
        return new PluginContentValue(Guid.Empty, Payload(new { latex }), ImmutableArray<Guid>.Empty,
            new PluginFallback("Inline Math", $"${latex}$"));
    }

    private static PluginPayload Payload<T>(T value)
        => PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));

    private static JsonElement Property(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
    private static string? String(JsonElement element, string name)
        => Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static bool Boolean(JsonElement element, string name, bool fallback)
        => Property(element, name) is { ValueKind: JsonValueKind.True } ? true
            : Property(element, name) is { ValueKind: JsonValueKind.False } ? false : fallback;
    private static string TrimFallback(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return text.Length >= 2 && text[0] == '$' && text[^1] == '$' ? text[1..^1] : text;
    }
}
