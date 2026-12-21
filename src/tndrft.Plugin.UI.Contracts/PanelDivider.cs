using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace tndrft.Plugin.UI.Contracts;

public enum PanelDividerExtent
{
    Full,
    Inset
}

/// <summary>Semantic one-pixel separator between functional regions of one panel.</summary>
public sealed class PanelDivider : Control
{
    private const double LogicalThickness = 1d;

    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<PanelDivider, Orientation>(nameof(Orientation), Orientation.Horizontal);

    public static readonly StyledProperty<PanelDividerExtent> ExtentProperty =
        AvaloniaProperty.Register<PanelDivider, PanelDividerExtent>(nameof(Extent));

    public static readonly StyledProperty<double> InsetProperty =
        AvaloniaProperty.Register<PanelDivider, double>(nameof(Inset), 8d);

    public static readonly StyledProperty<IBrush?> BrushProperty =
        AvaloniaProperty.Register<PanelDivider, IBrush?>(nameof(Brush));

    static PanelDivider()
    {
        AffectsMeasure<PanelDivider>(OrientationProperty);
        AffectsRender<PanelDivider>(OrientationProperty, ExtentProperty, InsetProperty, BrushProperty);
    }

    public PanelDivider()
    {
        IsHitTestVisible = false;
        SemanticTheme.BindBrush(this, BrushProperty, "PanelDividerBrush");
    }

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public PanelDividerExtent Extent
    {
        get => GetValue(ExtentProperty);
        set => SetValue(ExtentProperty, value);
    }

    public double Inset
    {
        get => GetValue(InsetProperty);
        set => SetValue(InsetProperty, value);
    }

    public IBrush? Brush
    {
        get => GetValue(BrushProperty);
        set => SetValue(BrushProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
        => Orientation == Orientation.Horizontal
            ? new Size(0, LogicalThickness)
            : new Size(LogicalThickness, 0);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var brush = Brush ?? throw new UiThemeContractException(
            "Required semantic brush resource 'PanelDividerBrush' is missing or has the wrong type.");
        var inset = Extent == PanelDividerExtent.Inset ? Math.Max(0, Inset) : 0;
        var pen = new Pen(brush, LogicalThickness);
        if (Orientation == Orientation.Horizontal)
        {
            context.DrawLine(pen, new Point(inset, LogicalThickness / 2), new Point(Math.Max(inset, Bounds.Width - inset), LogicalThickness / 2));
        }
        else
        {
            context.DrawLine(pen, new Point(LogicalThickness / 2, inset), new Point(LogicalThickness / 2, Math.Max(inset, Bounds.Height - inset)));
        }
    }
}
