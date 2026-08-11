namespace MERD.Domain.Blocks;

public sealed class HorizontalRuleBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.HorizontalRule;
    public double ThicknessPt { get; set; } = 1d;
    public string ColorHex { get; set; } = "#FF808080";
}
