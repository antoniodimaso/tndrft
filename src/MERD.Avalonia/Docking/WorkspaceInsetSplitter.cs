using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Dock.Controls.ProportionalStackPanel;

namespace MERD.Avalonia.Docking;

internal sealed class WorkspaceInsetSplitter : ProportionalStackPanelSplitter
{
    private readonly Action<WorkspaceInsetSplitter> _register;
    private readonly Action<WorkspaceInsetSplitter> _unregister;
    private readonly Func<bool> _isDividerVisible;
    private bool _hostDriven;

    public WorkspaceInsetSplitter(
        Action<WorkspaceInsetSplitter> register,
        Action<WorkspaceInsetSplitter> unregister,
        Func<bool> isDividerVisible)
    {
        _register = register ?? throw new ArgumentNullException(nameof(register));
        _unregister = unregister ?? throw new ArgumentNullException(nameof(unregister));
        _isDividerVisible = isDividerVisible ?? throw new ArgumentNullException(nameof(isDividerVisible));
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    public bool BeginResize(PointerPressedEventArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(eventArgs);
        if (!IsResizingEnabled) return false;
        _hostDriven = true;
        base.OnPointerPressed(eventArgs);
        return true;
    }

    public void ContinueResize(PointerEventArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(eventArgs);
        base.OnPointerMoved(eventArgs);
    }

    public void EndResize(PointerReleasedEventArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(eventArgs);
        base.OnPointerReleased(eventArgs);
        _hostDriven = false;
    }

    protected override void OnPointerMoved(PointerEventArgs eventArgs)
    {
        if (!_hostDriven)
        {
            base.OnPointerMoved(eventArgs);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs eventArgs)
    {
        if (!_hostDriven) base.OnPointerReleased(eventArgs);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!_isDividerVisible()
            || BorderBrush is null
            || Bounds.Width <= 0
            || Bounds.Height <= 0)
        {
            return;
        }
        var pen = new Pen(BorderBrush, 1);
        if (Bounds.Width <= Bounds.Height)
        {
            var x = Bounds.Width / 2;
            context.DrawLine(pen, new Point(x, 0), new Point(x, Bounds.Height));
        }
        else
        {
            var y = Bounds.Height / 2;
            context.DrawLine(pen, new Point(0, y), new Point(Bounds.Width, y));
        }
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs eventArgs)
        => _register(this);

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs eventArgs)
        => _unregister(this);
}
