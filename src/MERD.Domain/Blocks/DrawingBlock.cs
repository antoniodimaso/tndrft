namespace MERD.Domain.Blocks;

public sealed class DrawingBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Drawing;
    public double WidthMm { get; set; } = 150d;
    public double HeightMm { get; set; } = 85d;
    public BlockAlignment Alignment { get; set; } = BlockAlignment.Center;
    public string BackgroundHex { get; set; } = "#FFFFFFFF";
    public List<DrawingStroke> Strokes { get; set; } = [];
    public string? Caption { get; set; }
}

public sealed class DrawingStroke
{
    public string ColorHex { get; set; } = "#FF111111";
    public double ThicknessMm { get; set; } = 0.7d;
    public List<NormalizedPoint> Points { get; set; } = [];
}

public readonly record struct NormalizedPoint(double X, double Y)
{
    public NormalizedPoint Clamp() => new(Math.Clamp(X, 0d, 1d), Math.Clamp(Y, 0d, 1d));
}
