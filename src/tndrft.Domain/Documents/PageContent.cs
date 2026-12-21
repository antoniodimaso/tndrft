using System.Collections.Immutable;
using tndrft.Domain.Blocks;

namespace tndrft.Domain.Documents;

public sealed record PageContent
{
    internal PageContent() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public PageSettings Settings { get; internal init; } = new();
    public ImmutableArray<DocumentBlock> Blocks { get; internal init; } = [ParagraphBlock.FromText(string.Empty)];
    public PluginPayload? ExtensionData { get; internal init; }

    public static PageContent Rehydrate(
        Guid id,
        PageSettings settings,
        IEnumerable<DocumentBlock> blocks,
        PluginPayload? extensionData = null)
    {
        if (id == Guid.Empty) throw new InvalidDataException("The page identifier cannot be empty.");
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(blocks);
        return new PageContent
        {
            Id = id,
            Settings = settings,
            Blocks = blocks.ToImmutableArray(),
            ExtensionData = extensionData
        };
    }

    public static PageContent Create(IEnumerable<DocumentBlock> blocks, PageSettings? settings = null)
        => Rehydrate(Guid.NewGuid(), settings ?? PageSettings.Create(), blocks);

    public PageContent WithBlocks(IEnumerable<DocumentBlock> blocks)
        => this with { Blocks = blocks.ToImmutableArray() };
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

    public static PageSettings Create(
        double widthMm = 210d,
        double heightMm = 297d,
        double marginTopMm = 20d,
        double marginRightMm = 20d,
        double marginBottomMm = 20d,
        double marginLeftMm = 20d,
        string backgroundHex = "#FFFFFFFF",
        PluginPayload? extensionData = null)
    {
        if (!double.IsFinite(widthMm) || widthMm <= 0) throw new ArgumentOutOfRangeException(nameof(widthMm));
        if (!double.IsFinite(heightMm) || heightMm <= 0) throw new ArgumentOutOfRangeException(nameof(heightMm));
        if (new[] { marginTopMm, marginRightMm, marginBottomMm, marginLeftMm }
            .Any(value => !double.IsFinite(value) || value < 0))
            throw new ArgumentOutOfRangeException(nameof(marginTopMm));
        ArgumentException.ThrowIfNullOrWhiteSpace(backgroundHex);
        return new PageSettings
        {
            WidthMm = widthMm,
            HeightMm = heightMm,
            MarginTopMm = marginTopMm,
            MarginRightMm = marginRightMm,
            MarginBottomMm = marginBottomMm,
            MarginLeftMm = marginLeftMm,
            BackgroundHex = backgroundHex,
            ExtensionData = extensionData
        };
    }
}
