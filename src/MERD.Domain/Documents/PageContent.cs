using System.Collections.Immutable;
using MERD.Domain.Blocks;

namespace MERD.Domain.Documents;

public sealed record PageContent
{
    internal PageContent() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public PageSettings Settings { get; internal init; } = new();
    public ImmutableArray<DocumentBlock> Blocks { get; internal init; } = [ParagraphBlock.FromText(string.Empty)];
    public PluginPayload? ExtensionData { get; internal init; }
}

public sealed record PageSettings
{
    internal PageSettings() { }

    public double WidthMm { get; internal init; } = 210d;
    public double HeightMm { get; internal init; } = 297d;
    public double MarginTopMm { get; internal init; } = 20d;
    public double MarginRightMm { get; internal init; } = 20d;
    public double MarginBottomMm { get; internal init; } = 20d;
    public double MarginLeftMm { get; internal init; } = 20d;
    public string BackgroundHex { get; internal init; } = "#FFFFFFFF";
    public PluginPayload? ExtensionData { get; internal init; }
}
