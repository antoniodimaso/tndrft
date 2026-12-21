using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using tndrft.Extensibility.Contributions;

namespace tndrft.Avalonia.Docking;

/// <summary>
/// Packs command controls into two stable lanes without changing declaration order.
/// The owning toolbar chooses orientation; contributors choose only a semantic footprint.
/// </summary>
public sealed class ToolbarCommandLayout : Panel
{
    public static readonly AttachedProperty<HostToolbarButtonLayout> CommandLayoutProperty =
        AvaloniaProperty.RegisterAttached<ToolbarCommandLayout, Control, HostToolbarButtonLayout>(
            "CommandLayout",
            HostToolbarButtonLayout.Compact);

    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, Orientation>(nameof(Orientation));

    public static readonly StyledProperty<double> LaneExtentProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, double>(nameof(LaneExtent));

    public static readonly StyledProperty<double> CompactMinimumWidthProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, double>(nameof(CompactMinimumWidth));

    public static readonly StyledProperty<double> LargeMinimumWidthProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, double>(nameof(LargeMinimumWidth));

    public static readonly StyledProperty<double> LargeMinimumDepthProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, double>(nameof(LargeMinimumDepth));

    public static readonly StyledProperty<double> WideMinimumWidthProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, double>(nameof(WideMinimumWidth));

    public static readonly StyledProperty<double> WideMaximumWidthProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, double>(nameof(WideMaximumWidth));

    public static readonly StyledProperty<double> CommandSpacingProperty =
        AvaloniaProperty.Register<ToolbarCommandLayout, double>(nameof(CommandSpacing));

    private IReadOnlyList<Rect> _arrangement = [];

    static ToolbarCommandLayout()
    {
        AffectsMeasure<ToolbarCommandLayout>(
            OrientationProperty,
            LaneExtentProperty,
            CompactMinimumWidthProperty,
            LargeMinimumWidthProperty,
            LargeMinimumDepthProperty,
            WideMinimumWidthProperty,
            WideMaximumWidthProperty,
            CommandSpacingProperty);
        AffectsParentMeasure<ToolbarCommandLayout>(CommandLayoutProperty);
    }

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public double LaneExtent
    {
        get => GetValue(LaneExtentProperty);
        set => SetValue(LaneExtentProperty, value);
    }

    public double CompactMinimumWidth
    {
        get => GetValue(CompactMinimumWidthProperty);
        set => SetValue(CompactMinimumWidthProperty, value);
    }

    public double LargeMinimumWidth
    {
        get => GetValue(LargeMinimumWidthProperty);
        set => SetValue(LargeMinimumWidthProperty, value);
    }

    public double LargeMinimumDepth
    {
        get => GetValue(LargeMinimumDepthProperty);
        set => SetValue(LargeMinimumDepthProperty, value);
    }

    public double WideMinimumWidth
    {
        get => GetValue(WideMinimumWidthProperty);
        set => SetValue(WideMinimumWidthProperty, value);
    }

    public double WideMaximumWidth
    {
        get => GetValue(WideMaximumWidthProperty);
        set => SetValue(WideMaximumWidthProperty, value);
    }

    public double CommandSpacing
    {
        get => GetValue(CommandSpacingProperty);
        set => SetValue(CommandSpacingProperty, value);
    }

    public static HostToolbarButtonLayout GetCommandLayout(Control control)
        => control.GetValue(CommandLayoutProperty);

    public static void SetCommandLayout(Control control, HostToolbarButtonLayout value)
        => control.SetValue(CommandLayoutProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var metrics = CreateMetrics();
        var inputs = new ToolbarCommandLayoutInput[Children.Count];
        var verticalWidth = Orientation == Orientation.Vertical && double.IsFinite(availableSize.Width)
            ? Math.Max(availableSize.Width, metrics.WideMinimumWidth)
            : double.PositiveInfinity;
        var compactVerticalWidth = double.IsFinite(verticalWidth)
            ? Math.Max(0, (verticalWidth - metrics.CommandSpacing) / 2)
            : double.PositiveInfinity;

        for (var index = 0; index < Children.Count; index++)
        {
            var child = Children[index];
            var layout = GetCommandLayout(child);
            var constraint = Orientation == Orientation.Horizontal
                ? layout switch
                {
                    HostToolbarButtonLayout.Compact => new Size(double.PositiveInfinity, metrics.LaneExtent),
                    HostToolbarButtonLayout.Large => new Size(double.PositiveInfinity, double.PositiveInfinity),
                    HostToolbarButtonLayout.Wide => new Size(metrics.WideMaximumWidth, metrics.LaneExtent),
                    _ => throw new InvalidOperationException($"Unknown toolbar command layout '{layout}'.")
                }
                : layout switch
                {
                    HostToolbarButtonLayout.Compact => new Size(compactVerticalWidth, metrics.LaneExtent),
                    HostToolbarButtonLayout.Large => new Size(verticalWidth, double.PositiveInfinity),
                    HostToolbarButtonLayout.Wide => new Size(verticalWidth, metrics.LaneExtent),
                    _ => throw new InvalidOperationException($"Unknown toolbar command layout '{layout}'.")
                };
            child.Measure(constraint);
            inputs[index] = new ToolbarCommandLayoutInput(layout, child.DesiredSize);
        }

        var plan = ToolbarCommandLayoutPlanner.Plan(inputs, Orientation, availableSize.Width, metrics);
        _arrangement = plan.Rectangles;
        return plan.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var inputs = Children
            .Select(child => new ToolbarCommandLayoutInput(GetCommandLayout(child), child.DesiredSize))
            .ToArray();
        var plan = ToolbarCommandLayoutPlanner.Plan(inputs, Orientation, finalSize.Width, CreateMetrics());
        _arrangement = plan.Rectangles;
        for (var index = 0; index < Children.Count; index++)
            Children[index].Arrange(_arrangement[index]);
        return finalSize;
    }

    private ToolbarCommandLayoutMetrics CreateMetrics()
    {
        var metrics = new ToolbarCommandLayoutMetrics(
            LaneExtent,
            CompactMinimumWidth,
            LargeMinimumWidth,
            LargeMinimumDepth,
            WideMinimumWidth,
            WideMaximumWidth,
            CommandSpacing);
        metrics.Validate();
        return metrics;
    }
}

internal readonly record struct ToolbarCommandLayoutInput(
    HostToolbarButtonLayout Layout,
    Size DesiredSize);

internal readonly record struct ToolbarCommandLayoutMetrics(
    double LaneExtent,
    double CompactMinimumWidth,
    double LargeMinimumWidth,
    double LargeMinimumDepth,
    double WideMinimumWidth,
    double WideMaximumWidth,
    double CommandSpacing)
{
    public void Validate()
    {
        double[] values =
        [
            LaneExtent,
            CompactMinimumWidth,
            LargeMinimumWidth,
            LargeMinimumDepth,
            WideMinimumWidth,
            WideMaximumWidth
        ];
        if (values.Any(value => !double.IsFinite(value) || value <= 0)
            || !double.IsFinite(CommandSpacing)
            || CommandSpacing < 0
            || WideMaximumWidth < WideMinimumWidth)
        {
            throw new InvalidOperationException("Toolbar command layout resources are invalid.");
        }
    }
}

internal readonly record struct ToolbarCommandLayoutPlan(
    Size DesiredSize,
    IReadOnlyList<Rect> Rectangles);

internal static class ToolbarCommandLayoutPlanner
{
    public static ToolbarCommandLayoutPlan Plan(
        IReadOnlyList<ToolbarCommandLayoutInput> inputs,
        Orientation orientation,
        double availableWidth,
        ToolbarCommandLayoutMetrics metrics)
        => orientation == Orientation.Horizontal
            ? PlanHorizontal(inputs, metrics)
            : PlanVertical(inputs, availableWidth, metrics);

    private static ToolbarCommandLayoutPlan PlanHorizontal(
        IReadOnlyList<ToolbarCommandLayoutInput> inputs,
        ToolbarCommandLayoutMetrics metrics)
    {
        var rectangles = new Rect[inputs.Count];
        var x = 0d;
        var occupiedRows = 0;
        var columnWidth = 0d;
        var depth = Math.Max(metrics.LaneExtent * 2, metrics.LargeMinimumDepth);
        var columnItems = new List<(int Index, int Row)>();

        void CompleteColumn()
        {
            if (columnItems.Count == 0) return;
            foreach (var item in columnItems)
                rectangles[item.Index] = new Rect(x, item.Row * metrics.LaneExtent, columnWidth, metrics.LaneExtent);
            x += columnWidth + metrics.CommandSpacing;
            occupiedRows = 0;
            columnWidth = 0;
            columnItems.Clear();
        }

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            if (input.Layout == HostToolbarButtonLayout.Large)
            {
                CompleteColumn();
                var largeWidth = Math.Max(metrics.LargeMinimumWidth, input.DesiredSize.Width);
                var largeDepth = Math.Max(metrics.LargeMinimumDepth, input.DesiredSize.Height);
                rectangles[index] = new Rect(x, 0, largeWidth, largeDepth);
                depth = Math.Max(depth, largeDepth);
                x += largeWidth + metrics.CommandSpacing;
                continue;
            }

            var width = input.Layout == HostToolbarButtonLayout.Wide
                ? Math.Clamp(input.DesiredSize.Width, metrics.WideMinimumWidth, metrics.WideMaximumWidth)
                : Math.Max(metrics.CompactMinimumWidth, input.DesiredSize.Width);
            columnItems.Add((index, occupiedRows));
            columnWidth = Math.Max(columnWidth, width);
            occupiedRows++;
            if (occupiedRows == 2) CompleteColumn();
        }
        CompleteColumn();

        var desiredWidth = inputs.Count == 0 ? 0 : Math.Max(0, x - metrics.CommandSpacing);
        return new ToolbarCommandLayoutPlan(
            new Size(desiredWidth, depth),
            rectangles);
    }

    private static ToolbarCommandLayoutPlan PlanVertical(
        IReadOnlyList<ToolbarCommandLayoutInput> inputs,
        double availableWidth,
        ToolbarCommandLayoutMetrics metrics)
    {
        var desiredIntrinsicWidth = inputs.Count == 0
            ? 0
            : inputs.Max(input => input.Layout switch
            {
                HostToolbarButtonLayout.Compact => Math.Max(metrics.CompactMinimumWidth, input.DesiredSize.Width) * 2
                    + metrics.CommandSpacing,
                HostToolbarButtonLayout.Large => Math.Max(metrics.LargeMinimumWidth, input.DesiredSize.Width),
                HostToolbarButtonLayout.Wide => Math.Clamp(input.DesiredSize.Width, metrics.WideMinimumWidth, metrics.WideMaximumWidth),
                _ => throw new InvalidOperationException($"Unknown toolbar command layout '{input.Layout}'.")
            });
        var width = double.IsFinite(availableWidth)
            ? Math.Max(availableWidth, metrics.WideMinimumWidth)
            : desiredIntrinsicWidth;
        var columnWidth = Math.Max(0, (width - metrics.CommandSpacing) / 2);
        var rectangles = new Rect[inputs.Count];
        var y = 0d;
        var compactInRow = 0;
        var compactRowHeight = metrics.LaneExtent;
        var compactRowIndices = new List<int>(2);

        void CompleteCompactRow()
        {
            if (compactInRow == 0) return;
            foreach (var index in compactRowIndices)
            {
                var rectangle = rectangles[index];
                rectangles[index] = new Rect(
                    rectangle.X,
                    rectangle.Y,
                    rectangle.Width,
                    compactRowHeight);
            }
            y += compactRowHeight + metrics.CommandSpacing;
            compactInRow = 0;
            compactRowHeight = metrics.LaneExtent;
            compactRowIndices.Clear();
        }

        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            if (input.Layout != HostToolbarButtonLayout.Compact)
            {
                CompleteCompactRow();
                var height = input.Layout == HostToolbarButtonLayout.Large
                    ? Math.Max(metrics.LargeMinimumDepth, input.DesiredSize.Height)
                    : Math.Max(metrics.LaneExtent, input.DesiredSize.Height);
                rectangles[index] = new Rect(0, y, width, height);
                y += height + metrics.CommandSpacing;
                continue;
            }

            compactRowHeight = Math.Max(compactRowHeight, input.DesiredSize.Height);
            rectangles[index] = new Rect(
                compactInRow * (columnWidth + metrics.CommandSpacing),
                y,
                columnWidth,
                compactRowHeight);
            compactRowIndices.Add(index);
            compactInRow++;
            if (compactInRow == 2) CompleteCompactRow();
        }
        CompleteCompactRow();

        var desiredHeight = inputs.Count == 0 ? 0 : Math.Max(0, y - metrics.CommandSpacing);
        return new ToolbarCommandLayoutPlan(new Size(width, desiredHeight), rectangles);
    }
}
