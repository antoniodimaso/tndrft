namespace MERD.Domain.Blocks;

public sealed class ImageBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Image;
    public Guid AssetId { get; set; }
    public double WidthMm { get; set; } = 120d;
    public double HeightMm { get; set; } = 80d;
    public BlockAlignment Alignment { get; set; } = BlockAlignment.Center;
    public string AltText { get; set; } = string.Empty;
    public string? Caption { get; set; }
    public bool PreserveAspectRatio { get; set; } = true;
}

public sealed class MathBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Math;
    public string Latex { get; set; } = @"f(x) = \frac{x^2 + 1}{x - 3}";
    public bool DisplayMode { get; set; } = true;
    public BlockAlignment Alignment { get; set; } = BlockAlignment.Center;
    public string? Caption { get; set; }
}

public sealed class HorizontalRuleBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.HorizontalRule;
    public double ThicknessPt { get; set; } = 1d;
    public string ColorHex { get; set; } = "#FF808080";
}

public enum BlockAlignment
{
    Left,
    Center,
    Right,
    Stretch
}
