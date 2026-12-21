using System.Collections.Immutable;
using System.Text.Json;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Math;

internal static class MathContentAdapter
{
    private const int MaxLatexLength = 1_000_000;
    private const int MaxCaptionLength = 10_000;

    public static PluginValidationResult ValidateBlock(PluginContentValue content)
        => Validate(content, inline: false);

    public static PluginValidationResult ValidateInline(PluginContentValue content)
        => Validate(content, inline: true);

    private static PluginValidationResult Validate(PluginContentValue content, bool inline)
    {
        try
        {
            using var document = content.Data.OpenDocument();
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return PluginValidationResult.Invalid("Math content must be a JSON object.");
            var latex = String(root, "latex");
            var issues = new List<string>();
            if (string.IsNullOrWhiteSpace(latex) || latex.Length > MaxLatexLength)
                issues.Add($"LaTeX must contain between 1 and {MaxLatexLength} characters.");
            if (!inline)
            {
                var alignment = String(root, "alignment") ?? "center";
                if (alignment is not ("left" or "center" or "right"))
                    issues.Add("Math alignment must be left, center, or right.");
                var displayMode = Property(root, "displayMode");
                if (displayMode.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False))
                    issues.Add("Math displayMode must be a boolean.");
                if (String(root, "caption") is { Length: > MaxCaptionLength })
                    issues.Add($"Math captions cannot exceed {MaxCaptionLength} characters.");
            }
            return issues.Count == 0 ? PluginValidationResult.Valid : PluginValidationResult.Invalid(issues);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return PluginValidationResult.Invalid($"Math content is invalid: {exception.Message}");
        }
    }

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
                latex = String(root, "latex") ?? block.RecoveryRepresentation?.PlainText ?? string.Empty,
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
            new PluginRecoveryPresentation("Math Formula", latex));
    }

    public static PluginPayload ToEditorInline(PluginContentValue content)
    {
        using var data = JsonDocument.Parse(content.Data.ToArray());
        var latex = String(data.RootElement, "latex") ?? TrimFallback(content.RecoveryRepresentation?.PlainText);
        return Payload(new { type = "inlineMath", attrs = new { latex } });
    }

    public static PluginContentValue FromEditorInline(PluginPayload editorNode)
    {
        using var node = JsonDocument.Parse(editorNode.ToArray());
        var latex = String(Property(node.RootElement, "attrs"), "latex")?.Trim() ?? string.Empty;
        return new PluginContentValue(Guid.Empty, Payload(new { latex }), ImmutableArray<Guid>.Empty,
            new PluginRecoveryPresentation("Inline Math", $"${latex}$"));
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
