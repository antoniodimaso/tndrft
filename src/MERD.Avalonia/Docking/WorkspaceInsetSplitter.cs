using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;
using Dock.Controls.ProportionalStackPanel;

namespace MERD.Avalonia.Docking;

internal sealed class WorkspaceInsetSplitter : ProportionalStackPanelSplitter
{
    private readonly Action<WorkspaceInsetSplitter> _register;
    private readonly Action<WorkspaceInsetSplitter> _unregister;

    private bool _hostDriven;

    public WorkspaceInsetSplitter(
        Action<WorkspaceInsetSplitter> register,
        Action<WorkspaceInsetSplitter> unregister)
    {
        _register = register ?? throw new ArgumentNullException(nameof(register));
        _unregister = unregister ?? throw new ArgumentNullException(nameof(unregister));
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    public void BeginResize(PointerPressedEventArgs eventArgs)
    {
        ArgumentNullException.ThrowIfNull(eventArgs);
        _hostDriven = true;
        base.OnPointerPressed(eventArgs);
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

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs eventArgs)
        => _register(this);

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs eventArgs)
        => _unregister(this);
}
