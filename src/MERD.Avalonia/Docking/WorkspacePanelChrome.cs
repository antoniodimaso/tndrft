using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Shared workspace chrome used by both Dock-hosted and fixed panels. Panel
/// behavior is supplied separately through capabilities; this control owns only
/// the common visual language.
/// </summary>
public class WorkspacePanelChrome : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<WorkspacePanelChrome, string?>(nameof(Title));

    public static readonly StyledProperty<object?> HeaderActionsProperty =
        AvaloniaProperty.Register<WorkspacePanelChrome, object?>(nameof(HeaderActions));

    public static readonly StyledProperty<bool> IsMovableProperty =
        AvaloniaProperty.Register<WorkspacePanelChrome, bool>(nameof(IsMovable));

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? HeaderActions
    {
        get => GetValue(HeaderActionsProperty);
        set => SetValue(HeaderActionsProperty, value);
    }

    public bool IsMovable
    {
        get => GetValue(IsMovableProperty);
        set => SetValue(IsMovableProperty, value);
    }
}

/// <summary>
/// The one header primitive for Editor, Ribbon and plug-in panels. It provides
/// consistent hover/press/drag feedback without consuming pointer events needed
/// by Dock.Avalonia.
/// </summary>
public sealed class WorkspacePanelHeader : ContentControl
{
    private const double DragThreshold = 4;
    private Point? _pressPoint;
    private IPointer? _pressedPointer;
    private bool _dragStarted;

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<WorkspacePanelHeader, string?>(nameof(Title));

    public static readonly StyledProperty<bool> IsMovableProperty =
        AvaloniaProperty.Register<WorkspacePanelHeader, bool>(nameof(IsMovable));

    public static readonly StyledProperty<object?> HeaderContentProperty =
        AvaloniaProperty.Register<WorkspacePanelHeader, object?>(nameof(HeaderContent));

    public static readonly StyledProperty<bool> ShowTitleProperty =
        AvaloniaProperty.Register<WorkspacePanelHeader, bool>(nameof(ShowTitle), true);

    public static readonly StyledProperty<bool> IsHostManagedDragProperty =
        AvaloniaProperty.Register<WorkspacePanelHeader, bool>(nameof(IsHostManagedDrag));

    public event EventHandler<WorkspacePanelHeaderDragEventArgs>? DragStarted;
    public event EventHandler<WorkspacePanelHeaderDragEventArgs>? DragCompleted;

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool IsMovable
    {
        get => GetValue(IsMovableProperty);
        set => SetValue(IsMovableProperty, value);
    }

    public object? HeaderContent
    {
        get => GetValue(HeaderContentProperty);
        set => SetValue(HeaderContentProperty, value);
    }

    public bool ShowTitle
    {
        get => GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
    }

    public bool IsHostManagedDrag
    {
        get => GetValue(IsHostManagedDragProperty);
        set => SetValue(IsHostManagedDragProperty, value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsMovable || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressPoint = e.GetPosition(this);
        _pressedPointer = e.Pointer;
        _dragStarted = false;
        if (IsHostManagedDrag) e.Pointer.Capture(this);
        PseudoClasses.Set(":pressed", true);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pressPoint is not { } origin || !ReferenceEquals(_pressedPointer, e.Pointer)) return;
        var current = e.GetPosition(this);
        if (Math.Abs(current.X - origin.X) >= DragThreshold
            || Math.Abs(current.Y - origin.Y) >= DragThreshold)
        {
            PseudoClasses.Set(":dragging", true);
            if (!_dragStarted)
            {
                _dragStarted = true;
                DragStarted?.Invoke(this, CreateDragEventArgs(e));
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!ReferenceEquals(_pressedPointer, e.Pointer)) return;
        if (_dragStarted) DragCompleted?.Invoke(this, CreateDragEventArgs(e));
        if (IsHostManagedDrag) e.Pointer.Capture(null);
        ResetInteractionState();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        ResetInteractionState();
    }

    internal void ResetInteractionState()
    {
        _pressPoint = null;
        _pressedPointer = null;
        _dragStarted = false;
        PseudoClasses.Set(":pressed", false);
        PseudoClasses.Set(":dragging", false);
    }

    internal void CancelInteraction()
    {
        _pressedPointer?.Capture(null);
        ResetInteractionState();
    }


    private WorkspacePanelHeaderDragEventArgs CreateDragEventArgs(PointerEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        return new WorkspacePanelHeaderDragEventArgs(
            topLevel is null ? default : topLevel.PointToScreen(e.GetPosition(topLevel)));
    }
}

public sealed class WorkspacePanelHeaderDragEventArgs(PixelPoint screenPosition) : EventArgs
{
    public PixelPoint ScreenPosition { get; } = screenPosition;
}

/// <summary>Compact icon-only action shared by every workspace header.</summary>
public sealed class WorkspacePanelActionButton : Button;
