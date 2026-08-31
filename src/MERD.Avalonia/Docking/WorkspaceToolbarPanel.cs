using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace MERD.Avalonia.Docking;

public sealed class WorkspaceToolbarPanel : Border
{
    public static readonly DirectProperty<WorkspaceToolbarPanel, ScrollViewer?> ScrollViewerProperty =
        AvaloniaProperty.RegisterDirect<WorkspaceToolbarPanel, ScrollViewer?>(
            nameof(ScrollViewer), panel => panel.ScrollViewer, (panel, value) => panel.ScrollViewer = value);

    private ScrollViewer? _scrollViewer;

    public ScrollViewer? ScrollViewer
    {
        get => _scrollViewer;
        set => SetAndRaise(ScrollViewerProperty, ref _scrollViewer, value);
    }

    public void ApplyPlacement(WorkspaceDockPlacement placement)
    {
        var scrollViewer = ScrollViewer
            ?? throw new InvalidOperationException("The workspace toolbar scroll viewer template part is unavailable.");
        var isVertical = placement is WorkspaceDockPlacement.Left or WorkspaceDockPlacement.Right;
        Classes.Set("vertical", isVertical);
        scrollViewer.HorizontalScrollBarVisibility = isVertical
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
        scrollViewer.VerticalScrollBarVisibility = isVertical
            ? ScrollBarVisibility.Auto
            : ScrollBarVisibility.Disabled;
    }
}
