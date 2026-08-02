using System.Text.Json;
using System.Text.Json.Serialization;
using MERD.Domain.Blocks;

namespace MERD.Domain.Documents;

public sealed class PageContent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public PageSettings Settings { get; set; } = new();
    public List<DocumentBlock> Blocks { get; set; } = [ParagraphBlock.FromText(string.Empty)];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public sealed class PageSettings
{
    public double WidthMm { get; set; } = 210d;
    public double HeightMm { get; set; } = 297d;
    public double MarginTopMm { get; set; } = 20d;
    public double MarginRightMm { get; set; } = 20d;
    public double MarginBottomMm { get; set; } = 20d;
    public double MarginLeftMm { get; set; } = 20d;
    public string BackgroundHex { get; set; } = "#FFFFFFFF";

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
