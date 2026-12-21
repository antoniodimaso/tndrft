using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Lectern;

public sealed record LecternState(
    Guid? PdfAssetId = null,
    string? PdfFileName = null,
    int PageNumber = 1,
    double PageOffsetRatio = 0,
    double ZoomPercent = 100,
    PluginPayload? ExtensionData = null);

public static class LecternStateCodec
{
    public const string TypeId = "state";
    public const int SchemaVersion = 2;

    public static LecternState Decode(PluginPayload payload)
    {
        var state = DecodeUnchecked(payload);
        var errors = ValidateState(state);
        if (!errors.IsDefaultOrEmpty) throw new InvalidDataException(errors[0]);
        return state;
    }

    public static PluginPayload Encode(LecternState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var errors = ValidateState(state);
        if (!errors.IsDefaultOrEmpty) throw new InvalidDataException(errors[0]);
        var json = state.ExtensionData?.ToJsonObject() ?? [];
        json["pdfAssetId"] = state.PdfAssetId?.ToString("D");
        json["pdfFileName"] = state.PdfFileName;
        json["pageNumber"] = state.PageNumber;
        json["pageOffsetRatio"] = state.PageOffsetRatio;
        json["zoomPercent"] = state.ZoomPercent;
        return PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(json));
    }

    public static PluginPayload MigrateFromV1(PluginPayload source)
    {
        var migrated = source.ToJsonObject();
        migrated.Remove("pdfPath");
        return PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(migrated));
    }

    public static PluginValidationResult Validate(PluginStateValue source)
    {
        try
        {
            var state = DecodeUnchecked(source.Payload);
            var errors = ValidateState(state);
            if (!errors.IsDefaultOrEmpty) return PluginValidationResult.Invalid(errors);
            var expected = state.PdfAssetId is { } id ? ImmutableArray.Create(id) : [];
            return source.AssetIds.SequenceEqual(expected)
                ? PluginValidationResult.Valid
                : PluginValidationResult.Invalid("Lectern state and asset references do not match.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            return PluginValidationResult.Invalid($"Lectern state is invalid: {exception.Message}");
        }
    }

    private static LecternState DecodeUnchecked(PluginPayload payload)
    {
        var json = payload.ToJsonObject();
        return new LecternState(
            ReadGuid(json, "pdfAssetId"),
            json["pdfFileName"]?.GetValue<string>(),
            json["pageNumber"]?.GetValue<int>() ?? 1,
            json["pageOffsetRatio"]?.GetValue<double>() ?? 0,
            json["zoomPercent"]?.GetValue<double>() ?? 100,
            ExtractExtension(json));
    }

    private static ImmutableArray<string> ValidateState(LecternState state)
    {
        if (state.PdfAssetId == Guid.Empty
            || state.PdfFileName is { Length: > 260 }
            || state.PageNumber < 1
            || !double.IsFinite(state.PageOffsetRatio) || state.PageOffsetRatio is < 0 or > 1
            || !double.IsFinite(state.ZoomPercent) || state.ZoomPercent is < 25 or > 200)
            return ["The Lectern document state is invalid."];
        return [];
    }

    private static Guid? ReadGuid(JsonObject json, string name)
    {
        var value = json[name]?.GetValue<string>();
        return string.IsNullOrWhiteSpace(value) ? null
            : Guid.TryParse(value, out var parsed) ? parsed
            : throw new InvalidDataException($"'{name}' is not a GUID.");
    }

    private static PluginPayload ExtractExtension(JsonObject json)
    {
        foreach (var name in new[] { "pdfAssetId", "pdfFileName", "pageNumber", "pageOffsetRatio", "zoomPercent", "pdfPath" })
            json.Remove(name);
        return PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(json));
    }
}
