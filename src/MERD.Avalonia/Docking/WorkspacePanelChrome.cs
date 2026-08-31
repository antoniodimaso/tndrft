using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using MERD.Avalonia.Services;
using Dock.Model.Core;
using Dock.Settings;
using Dock.Avalonia.Controls;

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

    public static readonly RoutedEvent<WorkspacePanelHeaderDragEventArgs> DragStartedEvent =
        RoutedEvent.Register<WorkspacePanelHeader, WorkspacePanelHeaderDragEventArgs>(
            nameof(DragStarted),
            RoutingStrategies.Bubble);

    public static readonly RoutedEvent<WorkspacePanelHeaderDragEventArgs> DragCompletedEvent =
        RoutedEvent.Register<WorkspacePanelHeader, WorkspacePanelHeaderDragEventArgs>(
            nameof(DragCompleted),
            RoutingStrategies.Bubble);

    public event EventHandler<WorkspacePanelHeaderDragEventArgs> DragStarted
    {
        add => AddHandler(DragStartedEvent, value);
        remove => RemoveHandler(DragStartedEvent, value);
    }

    public event EventHandler<WorkspacePanelHeaderDragEventArgs> DragCompleted
    {
        add => AddHandler(DragCompletedEvent, value);
        remove => RemoveHandler(DragCompletedEvent, value);
    }

    public WorkspacePanelHeader()
    {
        // ToolTabStrip handles pointer input for tab reordering. Tunnelling
        // handlers keep the shared header lifecycle informed even when a
        // descendant consumes the bubbling event.
        AddHandler(PointerPressedEvent, TrackPointerPressed, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, TrackPointerMoved, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, TrackPointerReleased, RoutingStrategies.Tunnel, true);
    }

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
        TrackPointerPressed(this, e);
    }

    private void TrackPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_pressedPointer is not null) return;
        if (e.Source is WorkspacePanelActionButton)
        {
            return;
        }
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
        TrackPointerMoved(this, e);
    }

    private void TrackPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressPoint is not { } origin || !ReferenceEquals(_pressedPointer, e.Pointer)) return;
        var current = e.GetPosition(this);
        if (Math.Abs(current.X - origin.X) >= DragThreshold
            || Math.Abs(current.Y - origin.Y) >= DragThreshold)
        {
            PseudoClasses.Set(":dragging", true);
            if (!_dragStarted)
            {
                _dragStarted = true;
                RaiseEvent(CreateDragEventArgs(e, DragStartedEvent));
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        TrackPointerReleased(this, e);
    }

    private void TrackPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(_pressedPointer, e.Pointer)) return;
        if (_dragStarted) RaiseEvent(CreateDragEventArgs(e, DragCompletedEvent));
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


    private WorkspacePanelHeaderDragEventArgs CreateDragEventArgs(
        PointerEventArgs e,
        RoutedEvent<WorkspacePanelHeaderDragEventArgs> routedEvent)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        return new WorkspacePanelHeaderDragEventArgs(
            topLevel is null ? default : topLevel.PointToScreen(e.GetPosition(topLevel)))
        {
            RoutedEvent = routedEvent
        };
    }
}

public sealed class WorkspacePanelHeaderDragEventArgs(PixelPoint screenPosition) : RoutedEventArgs
{
    public PixelPoint ScreenPosition { get; } = screenPosition;
}

/// <summary>Compact icon-only action shared by every workspace header.</summary>
public sealed class WorkspacePanelActionButton : Button;

public sealed class WorkspaceToolChromeParts : Control
{
    public static readonly StyledProperty<string?> PanelIdProperty =
        AvaloniaProperty.Register<WorkspaceToolChromeParts, string?>(nameof(PanelId));

    public static readonly DirectProperty<WorkspaceToolChromeParts, WorkspacePanelHeader?> HeaderProperty =
        AvaloniaProperty.RegisterDirect<WorkspaceToolChromeParts, WorkspacePanelHeader?>(
            nameof(Header), parts => parts.Header, (parts, value) => parts.Header = value);

    public static readonly DirectProperty<WorkspaceToolChromeParts, WorkspaceDockTargetLayer?> DockTargetLayerProperty =
        AvaloniaProperty.RegisterDirect<WorkspaceToolChromeParts, WorkspaceDockTargetLayer?>(
            nameof(DockTargetLayer), parts => parts.DockTargetLayer, (parts, value) => parts.DockTargetLayer = value);

    public static readonly DirectProperty<WorkspaceToolChromeParts, WorkspacePanelActionButton?> MenuButtonProperty =
        AvaloniaProperty.RegisterDirect<WorkspaceToolChromeParts, WorkspacePanelActionButton?>(
            nameof(MenuButton), parts => parts.MenuButton, (parts, value) => parts.MenuButton = value);

    public static readonly DirectProperty<WorkspaceToolChromeParts, WorkspacePanelActionButton?> CloseButtonProperty =
        AvaloniaProperty.RegisterDirect<WorkspaceToolChromeParts, WorkspacePanelActionButton?>(
            nameof(CloseButton), parts => parts.CloseButton, (parts, value) => parts.CloseButton = value);

    public static readonly DirectProperty<WorkspaceToolChromeParts, ContentPresenter?> ContentPresenterProperty =
        AvaloniaProperty.RegisterDirect<WorkspaceToolChromeParts, ContentPresenter?>(
            nameof(ContentPresenter), parts => parts.ContentPresenter, (parts, value) => parts.ContentPresenter = value);

    public static readonly RoutedEvent<RoutedEventArgs> RegistrationChangedEvent =
        RoutedEvent.Register<WorkspaceToolChromeParts, RoutedEventArgs>(
            "RegistrationChanged", RoutingStrategies.Bubble);

    private WorkspacePanelHeader? _header;
    private WorkspaceDockTargetLayer? _dockTargetLayer;
    private WorkspacePanelActionButton? _menuButton;
    private WorkspacePanelActionButton? _closeButton;
    private ContentPresenter? _contentPresenter;
    internal bool IsRegistered { get; private set; }

    public string? PanelId
    {
        get => GetValue(PanelIdProperty);
        set => SetValue(PanelIdProperty, value);
    }

    public WorkspacePanelHeader? Header
    {
        get => _header;
        set => SetAndRaise(HeaderProperty, ref _header, value);
    }

    public WorkspaceDockTargetLayer? DockTargetLayer
    {
        get => _dockTargetLayer;
        set => SetAndRaise(DockTargetLayerProperty, ref _dockTargetLayer, value);
    }

    public WorkspacePanelActionButton? MenuButton
    {
        get => _menuButton;
        set => SetAndRaise(MenuButtonProperty, ref _menuButton, value);
    }

    public WorkspacePanelActionButton? CloseButton
    {
        get => _closeButton;
        set => SetAndRaise(CloseButtonProperty, ref _closeButton, value);
    }

    public ContentPresenter? ContentPresenter
    {
        get => _contentPresenter;
        set => SetAndRaise(ContentPresenterProperty, ref _contentPresenter, value);
    }

    public ToolChromeControl Chrome => TemplatedParent as ToolChromeControl
        ?? throw new InvalidOperationException("Workspace chrome parts require a ToolChromeControl templated parent.");

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        IsRegistered = true;
        RaiseRegistrationChanged();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        IsRegistered = false;
        RaiseRegistrationChanged();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PanelIdProperty && IsRegistered)
        {
            RaiseRegistrationChanged();
        }
    }

    private void RaiseRegistrationChanged()
        => RaiseEvent(new RoutedEventArgs(RegistrationChangedEvent));
}

/// <summary>
/// Host-owned docking hit areas. The layer is present in every workspace dock
/// but exposes its four edge targets only while Dock.Avalonia is dragging a
/// panel. It deliberately contains no panel-specific behavior.
/// </summary>
public sealed class WorkspaceDockTargetLayer : Grid
{
    public static readonly RoutedEvent<RoutedEventArgs> RegistrationChangedEvent =
        RoutedEvent.Register<WorkspaceDockTargetLayer, RoutedEventArgs>(
            "RegistrationChanged", RoutingStrategies.Bubble);
    public static readonly StyledProperty<bool> IsEdgeBandProperty =
        AvaloniaProperty.Register<WorkspaceDockTargetLayer, bool>(nameof(IsEdgeBand));

    public static readonly StyledProperty<bool> IsWorkspaceRootProperty =
        AvaloniaProperty.Register<WorkspaceDockTargetLayer, bool>(nameof(IsWorkspaceRoot));

    private readonly Border[] _edgeTargets;
    private bool _isDragging;
    private bool _isEdgeBandSource;
    internal bool IsRegistered { get; private set; }

    public WorkspaceDockTargetLayer()
    {
        IsHitTestVisible = true;
        Background = UiThemeService.GetBrush("TransparentBrush");

        _edgeTargets =
        [
            CreateEdgeTarget(DockOperation.Top, "workspace-dock-edge-top"),
            CreateEdgeTarget(DockOperation.Bottom, "workspace-dock-edge-bottom"),
            CreateEdgeTarget(DockOperation.Left, "workspace-dock-edge-left"),
            CreateEdgeTarget(DockOperation.Right, "workspace-dock-edge-right")
        ];
        Children.AddRange(_edgeTargets);
        UpdateVisibility();
    }

    public bool IsEdgeBand
    {
        get => GetValue(IsEdgeBandProperty);
        set => SetValue(IsEdgeBandProperty, value);
    }

    public bool IsWorkspaceRoot
    {
        get => GetValue(IsWorkspaceRootProperty);
        set => SetValue(IsWorkspaceRootProperty, value);
    }

    public bool IsDragging
    {
        get => _isDragging;
        set
        {
            if (_isDragging == value) return;
            _isDragging = value;
            UpdateVisibility();
        }
    }

    public bool IsEdgeBandSource
    {
        get => _isEdgeBandSource;
        set
        {
            if (_isEdgeBandSource == value) return;
            _isEdgeBandSource = value;
            UpdateVisibility();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsEdgeBandProperty
            || change.Property == IsWorkspaceRootProperty)
        {
            UpdateVisibility();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        IsRegistered = true;
        RaiseEvent(new RoutedEventArgs(RegistrationChangedEvent));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        IsRegistered = false;
        RaiseEvent(new RoutedEventArgs(RegistrationChangedEvent));
        base.OnDetachedFromVisualTree(e);
    }

    private static Border CreateEdgeTarget(DockOperation operation, string className)
    {
        var edgeThickness = UiThemeService.GetResource<double>("WorkspaceDockEdgeTargetThickness");
        var target = new Border
        {
            Background = UiThemeService.GetBrush("TransparentBrush"),
            IsHitTestVisible = true,
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Stretch,
            ZIndex = UiThemeService.GetResource<int>("WorkspaceDockTargetZIndex")
        };
        target.Classes.Add(className);
        DockProperties.SetIsDropArea(target, true);
        DockProperties.SetIsDockTarget(target, true);
        DockProperties.SetIsDropEnabled(target, true);
        DockProperties.SetShowDockIndicatorOnly(target, true);
        DockProperties.SetIndicatorDockOperation(target, operation);
        switch (operation)
        {
            case DockOperation.Top:
                target.Height = edgeThickness;
                target.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top;
                break;
            case DockOperation.Bottom:
                target.Height = edgeThickness;
                target.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Bottom;
                break;
            case DockOperation.Left:
                target.Width = edgeThickness;
                target.Margin = new Thickness(0, edgeThickness, 0, edgeThickness);
                target.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left;
                break;
            case DockOperation.Right:
                target.Width = edgeThickness;
                target.Margin = new Thickness(0, edgeThickness, 0, edgeThickness);
                target.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Right;
                break;
        }
        return target;
    }

    private void UpdateVisibility()
    {
        // Root targets are exclusively for moving the structural edge band.
        // Normal panels use the edges of visible groups; this keeps every
        // normal split inside the content tree and therefore below/above the
        // full-width Ribbon. Top/bottom own the semantic edge corners deterministically.
        var visible = _isDragging
            && !IsWorkspaceRoot
            && !IsEdgeBand
            && !_isEdgeBandSource;
        for (var index = 0; index < _edgeTargets.Length; index++)
        {
            var isVerticalEdge = index is 0 or 1;
            _edgeTargets[index].IsVisible = visible
                || (_isDragging && IsWorkspaceRoot && _isEdgeBandSource && isVerticalEdge);
        }
        IsVisible = visible || (_isDragging && IsWorkspaceRoot && _isEdgeBandSource);
    }

    internal DockOperation? FindVisibleEdge(Point point)
    {
        for (var index = 0; index < _edgeTargets.Length; index++)
        {
            if (_edgeTargets[index] is { IsVisible: true } target
                && target.Bounds.Contains(point))
            {
                return index switch
                {
                    0 => DockOperation.Top,
                    1 => DockOperation.Bottom,
                    2 => DockOperation.Left,
                    3 => DockOperation.Right,
                    _ => null
                };
            }
        }
        return null;
    }
}
