using System.Text.Json.Nodes;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Media;

internal static class MediaContentValidator
{
    internal const int MaxStrokes = 4_096;
    internal const int MaxPointsPerStroke = 16_384;
    internal const int MaxPoints = 65_536;
    private const int MaxTextLength = 10_000;

    public static PluginValidationResult ValidateImage(PluginContentValue content)
    {
        try
        {
            var data = content.Data.ToJsonObject();
            var issues = new List<string>();
            var assetId = ReadGuid(data, "assetId");
            if (assetId is null || assetId == Guid.Empty
                || content.AssetIds.Length != 1
                || content.AssetIds[0] != assetId)
            {
                issues.Add("Image payload and asset references must identify the same single asset.");
            }
            ValidateDimension(data, "widthMm", issues);
            ValidateDimension(data, "heightMm", issues);
            ValidateAlignment(data, issues);
            ValidateText(data, "alt", required: true, issues);
            ValidateText(data, "caption", required: false, issues);
            if (data["preserveAspectRatio"] is { } preserveAspectRatio
                && (preserveAspectRatio is not JsonValue value
                    || !value.TryGetValue<bool>(out _)))
            {
                issues.Add("Image preserveAspectRatio must be a boolean.");
            }
            return Result(issues);
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return PluginValidationResult.Invalid($"Image content is invalid: {exception.Message}");
        }
    }

    public static PluginValidationResult ValidateCanvas(PluginContentValue content)
    {
        try
        {
            var data = content.Data.ToJsonObject();
            var issues = new List<string>();
            if (!content.AssetIds.IsDefaultOrEmpty)
                issues.Add("Canvas content cannot reference project assets.");
            ValidateDimension(data, "widthMm", issues);
            ValidateDimension(data, "heightMm", issues);
            ValidateAlignment(data, issues);
            if (!TryReadString(data, "backgroundHex", out var background)
                || !IsArgbColor(background))
            {
                issues.Add("Canvas background color is invalid.");
            }
            ValidateText(data, "caption", required: false, issues);

            if (data["strokes"] is not JsonArray strokes)
            {
                issues.Add("Canvas strokes must be an array.");
                return Result(issues);
            }
            if (strokes.Count > MaxStrokes)
            {
                issues.Add($"A canvas cannot contain more than {MaxStrokes} strokes.");
                return Result(issues);
            }

            long totalPoints = 0;
            foreach (var strokeNode in strokes)
            {
                if (strokeNode is not JsonObject stroke)
                {
                    issues.Add("Every canvas stroke must be an object.");
                    continue;
                }
                if (!TryReadString(stroke, "colorHex", out var color) || !IsArgbColor(color))
                    issues.Add("A canvas stroke has an invalid color.");
                if (!TryReadFiniteDouble(stroke, "thicknessMm", out var thickness)
                    || thickness is < 0.01 or > 100)
                    issues.Add("A canvas stroke has an invalid thickness.");
                if (stroke["points"] is not JsonArray points)
                {
                    issues.Add("Every canvas stroke must contain a point array.");
                    continue;
                }
                if (points.Count > MaxPointsPerStroke)
                {
                    issues.Add($"A canvas stroke cannot contain more than {MaxPointsPerStroke} points.");
                    continue;
                }
                totalPoints += points.Count;
                if (totalPoints > MaxPoints)
                {
                    issues.Add($"A canvas cannot contain more than {MaxPoints} points.");
                    return Result(issues);
                }
                foreach (var pointNode in points)
                {
                    if (pointNode is not JsonObject point
                        || !TryReadFiniteDouble(point, "x", out var x)
                        || !TryReadFiniteDouble(point, "y", out var y)
                        || x is < 0 or > 1
                        || y is < 0 or > 1)
                    {
                        issues.Add("A canvas point must contain normalized finite coordinates.");
                        break;
                    }
                }
            }
            return Result(issues);
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return PluginValidationResult.Invalid($"Canvas content is invalid: {exception.Message}");
        }
    }

    private static PluginValidationResult Result(List<string> issues)
        => issues.Count == 0 ? PluginValidationResult.Valid : PluginValidationResult.Invalid(issues);

    private static void ValidateDimension(JsonObject data, string property, List<string> issues)
    {
        if (!TryReadFiniteDouble(data, property, out var value) || value is < 1 or > 10_000)
            issues.Add($"Media property '{property}' must be finite and between 1 and 10000.");
    }

    private static void ValidateAlignment(JsonObject data, List<string> issues)
    {
        if (!TryReadString(data, "alignment", out var alignment)
            || alignment is not ("left" or "center" or "right"))
            issues.Add("Media alignment must be left, center, or right.");
    }

    private static void ValidateText(JsonObject data, string property, bool required, List<string> issues)
    {
        if (data[property] is null)
        {
            if (required) issues.Add($"Media property '{property}' is required.");
            return;
        }
        if (!TryReadString(data, property, out var value)
            || value.Length > MaxTextLength
            || required && string.IsNullOrWhiteSpace(value))
            issues.Add($"Media property '{property}' is invalid.");
    }

    private static Guid? ReadGuid(JsonObject data, string property)
        => TryReadString(data, property, out var value) && Guid.TryParse(value, out var result)
            ? result
            : null;

    private static bool TryReadString(JsonObject data, string property, out string value)
    {
        value = string.Empty;
        if (data[property] is not JsonValue node
            || !node.TryGetValue<string>(out var parsed)
            || parsed is null)
            return false;
        value = parsed;
        return true;
    }

    private static bool TryReadFiniteDouble(JsonObject data, string property, out double value)
    {
        value = default;
        return data[property] is JsonValue node
               && node.TryGetValue(out value)
               && double.IsFinite(value);
    }

    private static bool IsArgbColor(string value)
    {
        if (value.Length != 9 || value[0] != '#') return false;
        for (var index = 1; index < value.Length; index++)
        {
            if (!Uri.IsHexDigit(value[index])) return false;
        }
        return true;
    }
}
