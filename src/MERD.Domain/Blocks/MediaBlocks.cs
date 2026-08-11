namespace MERD.Domain.Blocks;

public sealed record HorizontalRuleBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.HorizontalRule;
    public double ThicknessPt { get; init; } = 1d;
    public string ColorHex { get; init; } = "#FF808080";
}
