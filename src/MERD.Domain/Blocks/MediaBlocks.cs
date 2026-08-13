namespace MERD.Domain.Blocks;

public sealed record HorizontalRuleBlock : DocumentBlock
{
    internal HorizontalRuleBlock() { }

    public override BlockKind Kind => BlockKind.HorizontalRule;
    public double ThicknessPt { get; internal init; } = 1d;
    public string ColorHex { get; internal init; } = "#FF808080";
}
