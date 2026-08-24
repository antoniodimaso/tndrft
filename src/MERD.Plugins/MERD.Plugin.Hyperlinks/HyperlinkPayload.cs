using System.Text.Json;
using System.Text;
using MERD.Kernel;
using MERD.Plugin.SDK;

namespace MERD.Plugin.Hyperlinks;

/// <summary>
/// Versioned opaque payloads used by the hyperlink inline mark.
/// The host only transports these values; target semantics belong to this plugin.
/// </summary>
public static class HyperlinkPayload
{
    public const string TypeId = "hyperlink";
    public const int CurrentSchemaVersion = 1;
    public const int MaxNameLength = 240;
    public const int MaxUrlLength = 8_192;

    public static PluginPayload LinkToPage(Guid pageNodeId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(pageNodeId, Guid.Empty);
        return Payload(new
        {
            kind = "link",
            target = "page",
            pageNodeId = pageNodeId.ToString("D")
        });
    }

    public static PluginPayload LinkToUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (url.Length > MaxUrlLength)
            throw new ArgumentOutOfRangeException(nameof(url));
        return Payload(new { kind = "link", target = "url", url });
    }

    public static PluginPayload LinkToAnchor(Guid anchorId, string? anchorName = null)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(anchorId, Guid.Empty);
        return Payload(new
        {
            kind = "link",
            target = "anchor",
            anchorId = anchorId.ToString("D"),
            anchorName = NormalizeName(anchorName)
        });
    }

    public static PluginPayload Anchor(Guid anchorId, string name)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(anchorId, Guid.Empty);
        var normalizedName = NormalizeName(name);
        if (normalizedName.Length == 0 || normalizedName.Length > MaxNameLength)
            throw new ArgumentException($"Anchor names must contain between 1 and {MaxNameLength} characters.", nameof(name));
        return Payload(new
        {
            kind = "anchor",
            anchorId = anchorId.ToString("D"),
            name = normalizedName
        });
    }

    public static PluginValidationResult Validate(PluginContentValue content)
    {
        try
        {
            using var document = content.Data.OpenDocument();
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return PluginValidationResult.Invalid("Hyperlink payload must be a JSON object.");

            var kind = StringProperty(root, "kind");
            if (string.Equals(kind, "anchor", StringComparison.Ordinal))
                return ValidateAnchor(root);
            if (string.Equals(kind, "link", StringComparison.Ordinal))
                return ValidateLink(root);
            return PluginValidationResult.Invalid("Hyperlink payload has an unsupported kind.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return PluginValidationResult.Invalid($"Hyperlink payload is invalid: {exception.Message}");
        }
    }

    public static bool TryRead(PluginPayload payload, out HyperlinkValue value)
    {
        ArgumentNullException.ThrowIfNull(payload);
        try
        {
            using var document = payload.OpenDocument();
            var root = document.RootElement;
            var kind = StringProperty(root, "kind");
            var target = StringProperty(root, "target");
            var pageNodeId = GuidProperty(root, "pageNodeId");
            var anchorId = GuidProperty(root, "anchorId");
            var url = StringProperty(root, "url");
            var name = NormalizeName(StringProperty(root, "name"));
            var anchorName = NormalizeName(StringProperty(root, "anchorName"));
            value = new HyperlinkValue(kind, target, pageNodeId, anchorId, url, name, anchorName);
            return Validate(new PluginContentValue(Guid.Empty, payload, [])).IsValid;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            value = default!;
            return false;
        }
    }

    public static string NormalizeName(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string NormalizeNameKey(string? value)
        => NormalizeName(value).Normalize(NormalizationForm.FormKC).ToUpperInvariant();

    private static PluginValidationResult ValidateAnchor(JsonElement root)
    {
        var issues = new List<string>();
        if (!GuidProperty(root, "anchorId").HasValue)
            issues.Add("Anchor hyperlinks require a non-empty anchor identifier.");
        var name = NormalizeName(StringProperty(root, "name"));
        if (name.Length == 0 || name.Length > MaxNameLength)
            issues.Add($"Anchor names must contain between 1 and {MaxNameLength} characters.");
        return issues.Count == 0 ? PluginValidationResult.Valid : PluginValidationResult.Invalid(issues);
    }

    private static PluginValidationResult ValidateLink(JsonElement root)
    {
        var issues = new List<string>();
        switch (StringProperty(root, "target"))
        {
            case "page":
                if (!GuidProperty(root, "pageNodeId").HasValue)
                    issues.Add("Page hyperlinks require a non-empty page identifier.");
                break;
            case "url":
                var url = StringProperty(root, "url");
                if (url.Length == 0 || url.Length > MaxUrlLength)
                    issues.Add($"URL hyperlinks must contain between 1 and {MaxUrlLength} characters.");
                break;
            case "anchor":
                if (!GuidProperty(root, "anchorId").HasValue)
                    issues.Add("Anchor hyperlinks require a non-empty target identifier.");
                break;
            default:
                issues.Add("Hyperlinks have an unsupported target kind.");
                break;
        }
        return issues.Count == 0 ? PluginValidationResult.Valid : PluginValidationResult.Invalid(issues);
    }

    private static PluginPayload Payload<T>(T value)
        => PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));

    private static string StringProperty(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static Guid? GuidProperty(JsonElement root, string name)
        => Guid.TryParse(StringProperty(root, name), out var value) && value != Guid.Empty
            ? value
            : null;
}

public sealed record HyperlinkValue(
    string Kind,
    string Target,
    Guid? PageNodeId,
    Guid? AnchorId,
    string Url,
    string Name,
    string AnchorName);
