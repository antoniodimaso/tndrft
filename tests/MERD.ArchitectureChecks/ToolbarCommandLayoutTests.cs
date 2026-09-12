using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MERD.Avalonia.Docking;
using MERD.Extensibility.Contributions;
using MERD.Plugin.UI.Contracts;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class ToolbarCommandLayoutTests
{
    private static readonly ToolbarCommandLayoutMetrics Metrics = new(
        LaneExtent: 30,
        CompactMinimumWidth: 32,
        LargeMinimumWidth: 56,
        LargeMinimumDepth: 60,
        WideMinimumWidth: 96,
        WideMaximumWidth: 180,
        CommandSpacing: 2);

    [Fact]
    public void HorizontalPackingUsesTwoLanesWithoutChangingDeclarationOrder()
    {
        ToolbarCommandLayoutInput[] commands =
        [
            new(HostToolbarButtonLayout.Wide, new Size(120, 30)),
            new(HostToolbarButtonLayout.Wide, new Size(140, 30)),
            new(HostToolbarButtonLayout.Large, new Size(70, 60)),
            new(HostToolbarButtonLayout.Compact, new Size(32, 30)),
            new(HostToolbarButtonLayout.Compact, new Size(32, 30))
        ];

        var plan = ToolbarCommandLayoutPlanner.Plan(
            commands, Orientation.Horizontal, double.PositiveInfinity, Metrics);

        Assert.Equal(new Size(246, 60), plan.DesiredSize);
        Assert.Equal(new Rect(0, 0, 140, 30), plan.Rectangles[0]);
        Assert.Equal(new Rect(0, 30, 140, 30), plan.Rectangles[1]);
        Assert.Equal(new Rect(142, 0, 70, 60), plan.Rectangles[2]);
        Assert.Equal(new Rect(214, 0, 32, 30), plan.Rectangles[3]);
        Assert.Equal(new Rect(214, 30, 32, 30), plan.Rectangles[4]);
    }

    [Fact]
    public void HorizontalPackingClampsWideCommandsButDoesNotDowngradeThem()
    {
        ToolbarCommandLayoutInput[] commands =
        [
            new(HostToolbarButtonLayout.Wide, new Size(40, 30)),
            new(HostToolbarButtonLayout.Wide, new Size(240, 30))
        ];

        var plan = ToolbarCommandLayoutPlanner.Plan(
            commands, Orientation.Horizontal, 80, Metrics);

        Assert.Equal(new Size(180, 60), plan.DesiredSize);
        Assert.All(plan.Rectangles, rectangle => Assert.Equal(180, rectangle.Width));
    }

    [Fact]
    public void VerticalPackingRotatesToTwoColumnsAndSpansLargeAndWideCommands()
    {
        ToolbarCommandLayoutInput[] commands =
        [
            new(HostToolbarButtonLayout.Compact, new Size(32, 30)),
            new(HostToolbarButtonLayout.Compact, new Size(32, 36)),
            new(HostToolbarButtonLayout.Wide, new Size(120, 30)),
            new(HostToolbarButtonLayout.Large, new Size(70, 60)),
            new(HostToolbarButtonLayout.Compact, new Size(32, 30))
        ];

        var plan = ToolbarCommandLayoutPlanner.Plan(commands, Orientation.Vertical, 220, Metrics);

        Assert.Equal(new Size(220, 162), plan.DesiredSize);
        Assert.Equal(new Rect(0, 0, 109, 36), plan.Rectangles[0]);
        Assert.Equal(new Rect(111, 0, 109, 36), plan.Rectangles[1]);
        Assert.Equal(new Rect(0, 38, 220, 30), plan.Rectangles[2]);
        Assert.Equal(new Rect(0, 70, 220, 60), plan.Rectangles[3]);
        Assert.Equal(new Rect(0, 132, 109, 30), plan.Rectangles[4]);
    }

    [Fact]
    public void CommandGroupBuildsCenteredFooterDividerAndTwoItemMoveMenu()
    {
        var group = new ToolbarCommandGroup
        {
            GroupId = "test.toolbar.group",
            Title = "Test",
            Child = new ToolbarCommandLayout()
        };

        group.InitializeChrome();
        group.UpdateMoveAvailability(canMovePrevious: false, canMoveNext: true);

        var root = Assert.IsType<Grid>(group.Child);
        Assert.Contains(root.Children, child => child is ToolbarDropIndicator);
        var chrome = Assert.Single(root.Children.OfType<Grid>());
        Assert.All(chrome.RowDefinitions, row => Assert.Equal(GridUnitType.Auto, row.Height.GridUnitType));
        Assert.Contains(chrome.Children, child => child is PanelDivider);
        var body = Assert.Single(chrome.Children.OfType<Border>());
        Assert.IsType<ToolbarCommandLayout>(body.Child);
        Assert.Contains("toolbar-command-group-body", body.Classes);
        var footer = Assert.Single(chrome.Children.OfType<Grid>());
        var dragSurface = Assert.Single(footer.Children.OfType<Border>());
        Assert.Equal(2, Grid.GetColumnSpan(dragSurface));
        var options = Assert.Single(footer.Children.OfType<Button>());
        var menu = Assert.IsType<MenuFlyout>(options.Flyout);
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(2, items.Length);
        Assert.False(items[0].IsEnabled);
        Assert.True(items[1].IsEnabled);
    }
}
