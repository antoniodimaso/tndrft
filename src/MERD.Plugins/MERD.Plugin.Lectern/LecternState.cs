using System.Text.Json;
using System.Text.Json.Serialization;

namespace MERD.Plugin.Lectern;

internal sealed class LecternState
{
    public Guid? PdfAssetId { get; set; }
    public string? PdfFileName { get; set; }
    public int PageNumber { get; set; } = 1;
    public double PageOffsetRatio { get; set; }
    public double ZoomPercent { get; set; } = 100;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public void Validate()
    {
        if (PdfAssetId == Guid.Empty
            || PdfFileName is { Length: > 260 }
            || PageNumber < 1
            || !double.IsFinite(PageOffsetRatio) || PageOffsetRatio is < 0 or > 1
            || !double.IsFinite(ZoomPercent) || ZoomPercent is < 25 or > 200)
        {
            throw new InvalidDataException("The Lectern document state is invalid.");
        }
    }
}
