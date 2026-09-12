using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MERD.Plugin.UI.Contracts;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Compact command-group chrome owned by the toolbar. It is intentionally not a
/// workspace panel and exposes only semantic ordering interactions.
/// </summary>
public sealed class ToolbarCommandGroup : Border
{
    private const double DragThreshold = 4;

    public static readonly StyledProperty<string> GroupIdProperty =
        AvaloniaProperty.Register<ToolbarCommandGroup, string>(nameof(GroupId), string.Empty);
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ToolbarCommandGroup, string>(nameof(Title), string.Empty);
    private ToolbarCommandLayout? _commandLayout;
    private ToolbarDropIndicator? _dropIndicator;
    private Border? _dragSurface;
    private MenuItem? _movePrevious;
    private MenuItem? _moveNext;
    private Point? _pressPoint;
    private IPointer? _pressedPointer;
    private PointerPressedEventArgs? _pressArgs;
    private bool _dragStarted;
    private bool _canMovePrevious;
    private bool _canMoveNext;
    private bool _isReorderingEnabled = true;
    private bool _initialized;

    public string GroupId
    {
        get => GetValue(GroupIdProperty);
        set => SetValue(GroupIdProperty, value);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    internal event EventHandler<PointerPressedEventArgs>? DragRequested;
    internal event EventHandler<int>? MoveRequested;

    internal void InitializeChrome()
    {
        if (_initialized) return;
        if (string.IsNullOrWhiteSpace(GroupId))
            throw new InvalidOperationException("A toolbar command group requires an identifier.");
        if (string.IsNullOrWhiteSpace(Title))
            throw new InvalidOperationException($"Toolbar command group '{GroupId}' requires a title.");
        _commandLayout = Child as ToolbarCommandLayout
            ?? throw new InvalidOperationException($"Toolbar command group '{GroupId}' requires host-owned command layout content.");
        _initialized = true;
        Classes.Add("toolbar-command-group");
        Child = null;

        _dragSurface = new Border
        {
            Classes = { "toolbar-command-group-drag-surface" },
            Focusable = true,
            Child = new TextBlock
            {
                Text = Title,
                Classes = { "toolbar-command-group-label" }
            }
        };
        AutomationProperties.SetName(_dragSurface, ToolbarPresentationText.ReorderGroup(Title));
        ToolTip.SetTip(_dragSurface, ToolbarPresentationText.DragGroup(Title));
        _dragSurface.PointerPressed += OnFooterPointerPressed;
        _dragSurface.PointerMoved += OnFooterPointerMoved;
        _dragSurface.PointerReleased += OnFooterPointerReleased;
        _dragSurface.PointerCaptureLost += OnFooterPointerCaptureLost;
        _dragSurface.KeyDown += OnFooterKeyDown;

        _movePrevious = CreateMoveItem(ToolbarPresentationText.MovePreviousLabel, -1);
        _moveNext = CreateMoveItem(ToolbarPresentationText.MoveNextLabel, 1);
        var menu = new MenuFlyout { Items = { _movePrevious, _moveNext } };
        var options = new Button
        {
            Content = ToolbarPresentationText.OptionsGlyph,
            Classes = { "toolbar-command-group-options" },
            Flyout = menu
        };
        AutomationProperties.SetName(options, ToolbarPresentationText.GroupOptions(Title));
        ToolTip.SetTip(options, ToolbarPresentationText.GroupOptions(Title));

        var footer = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
            Classes = { "toolbar-command-group-footer" }
        };
        Grid.SetColumnSpan(_dragSurface, 2);
        footer.Children.Add(_dragSurface);
        Grid.SetColumn(options, 1);
        footer.Children.Add(options);

        var layout = new Grid { RowDefinitions = RowDefinitions.Parse("Auto,Auto,Auto") };
        layout.Children.Add(new Border
        {
            Classes = { "toolbar-command-group-body" },
            Child = _commandLayout
        });
        var divider = new PanelDivider { Orientation = Orientation.Horizontal };
        Grid.SetRow(divider, 1);
        layout.Children.Add(divider);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        _dropIndicator = new ToolbarDropIndicator();
        var chrome = new Grid();
        chrome.Children.Add(layout);
        chrome.Children.Add(_dropIndicator);
        Child = chrome;
        UpdateMoveControls();
    }

    internal void ApplyOrientation(Orientation orientation, double availableCrossAxis)
    {
        Classes.Set("vertical", orientation == Orientation.Vertical);
        if (_commandLayout is null) return;
        _commandLayout.Orientation = orientation;
        _commandLayout.MaxWidth = orientation == Orientation.Vertical
            ? Math.Max(availableCrossAxis, 1)
            : double.PositiveInfinity;
    }

    internal void UpdateMoveAvailability(bool canMovePrevious, bool canMoveNext)
    {
        _canMovePrevious = canMovePrevious;
        _canMoveNext = canMoveNext;
        UpdateMoveControls();
    }

    internal void SetReorderingEnabled(bool enabled)
    {
        _isReorderingEnabled = enabled;
        if (_dragSurface is not null) _dragSurface.IsEnabled = enabled;
        UpdateMoveControls();
        if (!enabled) CancelPendingDrag();
    }

    internal void CompleteDrag()
    {
        Classes.Set("dragging", false);
        CancelPendingDrag();
    }

    internal void SetDropIndicator(bool? before, Orientation orientation)
    {
        if (_dropIndicator is null) return;
        var brush = before is null
            ? null
            : SemanticTheme.Require(this, ToolbarDropIndicator.IndicatorBrushResource);
        _dropIndicator.SetPosition(before, orientation, brush);
    }

    private MenuItem CreateMoveItem(string text, int offset)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => MoveRequested?.Invoke(this, offset);
        return item;
    }

    private void UpdateMoveControls()
    {
        if (_movePrevious is not null)
            _movePrevious.IsEnabled = _isReorderingEnabled && _canMovePrevious;
        if (_moveNext is not null)
            _moveNext.IsEnabled = _isReorderingEnabled && _canMoveNext;
    }

    private void OnFooterPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!_isReorderingEnabled
            || _pressedPointer is not null
            || !args.GetCurrentPoint(_dragSurface).Properties.IsLeftButtonPressed)
            return;
        _pressPoint = args.GetPosition(_dragSurface);
        _pressedPointer = args.Pointer;
        _pressArgs = args;
        _dragStarted = false;
        args.Pointer.Capture(_dragSurface);
    }

    private void OnFooterPointerMoved(object? sender, PointerEventArgs args)
    {
        if (_dragStarted
            || _pressPoint is not { } origin
            || !ReferenceEquals(_pressedPointer, args.Pointer))
            return;
        var current = args.GetPosition(_dragSurface);
        if (Math.Abs(current.X - origin.X) < DragThreshold
            && Math.Abs(current.Y - origin.Y) < DragThreshold)
            return;
        _dragStarted = true;
        Classes.Set("dragging", true);
        args.Pointer.Capture(null);
        DragRequested?.Invoke(this, _pressArgs!);
    }

    private void OnFooterPointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (!ReferenceEquals(_pressedPointer, args.Pointer)) return;
        args.Pointer.Capture(null);
        CancelPendingDrag();
    }

    private void OnFooterPointerCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        if (!_dragStarted) CancelPendingDrag();
    }

    private void OnFooterKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape) return;
        CancelPendingDrag();
        args.Handled = true;
    }

    private void CancelPendingDrag()
    {
        _pressedPointer?.Capture(null);
        _pressPoint = null;
        _pressedPointer = null;
        _pressArgs = null;
        _dragStarted = false;
    }
}

public sealed class ToolbarDropIndicator : Control
{
    internal static SemanticResourceKey<IBrush> IndicatorBrushResource { get; } = new("DockThemeAccentBrush");

    public static readonly StyledProperty<double> IndicatorThicknessProperty =
        AvaloniaProperty.Register<ToolbarDropIndicator, double>(nameof(IndicatorThickness));

    private bool? _before;
    private Orientation _orientation;

    internal IBrush? ActiveBrush { get; private set; }

    public ToolbarDropIndicator()
    {
        IsHitTestVisible = false;
    }

    public double IndicatorThickness
    {
        get => GetValue(IndicatorThicknessProperty);
        set => SetValue(IndicatorThicknessProperty, value);
    }

    internal void SetPosition(bool? before, Orientation orientation, IBrush? brush)
    {
        if (before is not null && brush is null)
            throw new ArgumentException("An active toolbar drop indicator requires a brush.", nameof(brush));
        _before = before;
        _orientation = orientation;
        ActiveBrush = brush;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_before is not { } before) return;
        if (!double.IsFinite(IndicatorThickness) || IndicatorThickness <= 0)
            throw new InvalidOperationException("Toolbar drop indicator thickness resource is invalid.");
        var brush = ActiveBrush ?? throw new InvalidOperationException("The toolbar drop indicator lost its active brush.");
        var pen = new Pen(brush, IndicatorThickness);
        if (_orientation == Orientation.Horizontal)
        {
            var x = before ? IndicatorThickness / 2 : Math.Max(0, Bounds.Width - IndicatorThickness / 2);
            context.DrawLine(pen, new Point(x, 0), new Point(x, Bounds.Height));
        }
        else
        {
            var y = before ? IndicatorThickness / 2 : Math.Max(0, Bounds.Height - IndicatorThickness / 2);
            context.DrawLine(pen, new Point(0, y), new Point(Bounds.Width, y));
        }
    }
}
