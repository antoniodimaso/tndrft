using Avalonia.Layout;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace MERD.Avalonia.Docking;

internal static class WorkspaceToolbarLayout
{
    public static void Apply(Control content, WorkspaceDockPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(content);
        var scrollViewer = content.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        var stacks = content.GetVisualDescendants().OfType<StackPanel>().ToArray();
        if (scrollViewer is null || stacks.Length < 2) return;

        var isVertical = placement is WorkspaceDockPlacement.Left or WorkspaceDockPlacement.Right;
        stacks[0].Orientation = isVertical
            ? Orientation.Vertical
            : Orientation.Horizontal;
        stacks[1].Orientation = isVertical
            ? Orientation.Vertical
            : Orientation.Horizontal;
        foreach (var group in content.GetVisualDescendants()
                     .OfType<Border>()
                     .Where(border => border.Classes.Contains("toolbar-group")))
        {
            foreach (var groupStack in group.GetVisualDescendants().OfType<StackPanel>())
            {
                groupStack.Orientation = isVertical
                    ? Orientation.Vertical
                    : Orientation.Horizontal;
            }
        }
        scrollViewer.HorizontalScrollBarVisibility = isVertical
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
        scrollViewer.VerticalScrollBarVisibility = isVertical
            ? ScrollBarVisibility.Auto
            : ScrollBarVisibility.Disabled;
    }
}
