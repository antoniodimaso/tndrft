namespace tndrft.Domain.Blocks;

public sealed record HorizontalRuleBlock : DocumentBlock
{
    internal HorizontalRuleBlock() { }

    public override BlockKind Kind => BlockKind.HorizontalRule;
    public double ThicknessPt { get; internal init; } = 1d;
    public string ColorHex { get; internal init; } = "#FF808080";

    public static HorizontalRuleBlock Create(Guid id, double thicknessPt, string colorHex)
    {
        if (id == Guid.Empty) throw new ArgumentException("The block identifier cannot be empty.", nameof(id));
        if (!double.IsFinite(thicknessPt) || thicknessPt <= 0) throw new ArgumentOutOfRangeException(nameof(thicknessPt));
        ArgumentException.ThrowIfNullOrWhiteSpace(colorHex);
        return new HorizontalRuleBlock { Id = id, ThicknessPt = thicknessPt, ColorHex = colorHex };
    }

    public static HorizontalRuleBlock Create(double thicknessPt = 1d, string colorHex = "#FF808080")
        => Create(Guid.NewGuid(), thicknessPt, colorHex);
}
