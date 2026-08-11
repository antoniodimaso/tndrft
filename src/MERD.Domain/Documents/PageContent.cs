using System.Collections.Immutable;
using MERD.Domain.Blocks;
using MERD.Plugin.SDK;

namespace MERD.Domain.Documents;

public sealed record PageContent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public PageSettings Settings { get; init; } = new();
    public ImmutableArray<DocumentBlock> Blocks { get; init; } = [ParagraphBlock.FromText(string.Empty)];
    public PluginPayload? ExtensionData { get; init; }
}

public sealed record PageSettings
{
    public double WidthMm { get; init; } = 210d;
    public double HeightMm { get; init; } = 297d;
    public double MarginTopMm { get; init; } = 20d;
    public double MarginRightMm { get; init; } = 20d;
    public double MarginBottomMm { get; init; } = 20d;
    public double MarginLeftMm { get; init; } = 20d;
    public string BackgroundHex { get; init; } = "#FFFFFFFF";
    public PluginPayload? ExtensionData { get; init; }
}
