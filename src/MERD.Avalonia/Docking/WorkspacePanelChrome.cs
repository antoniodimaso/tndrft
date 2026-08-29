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

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<WorkspacePanelHeader, string?>(nameof(Title));

    public static readonly StyledProperty<bool> IsMovableProperty =
        AvaloniaProperty.Register<WorkspacePanelHeader, bool>(nameof(IsMovable));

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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsMovable || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressPoint = e.GetPosition(this);
        _pressedPointer = e.Pointer;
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
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (ReferenceEquals(_pressedPointer, e.Pointer)) ResetInteractionState();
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
        PseudoClasses.Set(":pressed", false);
        PseudoClasses.Set(":dragging", false);
    }
}

/// <summary>Compact icon-only action shared by every workspace header.</summary>
public sealed class WorkspacePanelActionButton : Button;
