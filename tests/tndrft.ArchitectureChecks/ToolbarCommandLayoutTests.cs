using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Xml.Linq;
using tndrft.Avalonia.Docking;
using tndrft.Extensibility.Contributions;
using tndrft.Plugin.UI.Contracts;
using Xunit;

namespace tndrft.ArchitectureChecks;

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
    public void LargeCommandGrowsWithItsMeasuredContent()
    {
        var layout = new ToolbarCommandLayout
        {
            Orientation = Orientation.Horizontal,
            LaneExtent = Metrics.LaneExtent,
            CompactMinimumWidth = Metrics.CompactMinimumWidth,
            LargeMinimumWidth = Metrics.LargeMinimumWidth,
            LargeMinimumDepth = Metrics.LargeMinimumDepth,
            WideMinimumWidth = Metrics.WideMinimumWidth,
            WideMaximumWidth = Metrics.WideMaximumWidth,
            CommandSpacing = Metrics.CommandSpacing
        };
        var content = new Border { Width = 230, Height = 66 };
        ToolbarCommandLayout.SetCommandLayout(content, HostToolbarButtonLayout.Large);
        layout.Children.Add(content);

        layout.Measure(new Size(double.PositiveInfinity, 82));

        Assert.Equal(new Size(230, 66), layout.DesiredSize);
        layout.Arrange(new Rect(0, 0, 230, 66));
        Assert.Equal(new Rect(0, 0, 230, 66), content.Bounds);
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
        Assert.Equal("⋯", options.Content);
        var menu = Assert.IsType<MenuFlyout>(options.Flyout);
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(2, items.Length);
        Assert.False(items[0].IsEnabled);
        Assert.True(items[1].IsEnabled);

    }

    [Fact]
    public void CompactGroupsHaveStaticFootersAndTheWorkspaceHasAMenuDivider()
    {
        var root = FindRepositoryRoot();
        var styles = XDocument.Load(Path.Combine(root, "src", "tndrft.Avalonia", "App.axaml"));
        var resources = styles.Descendants()
            .Where(element => element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) is not null)
            .ToDictionary(element => (string)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))!);
        var padding = Thickness.Parse(resources["ToolbarGroupCommandPadding"].Value);
        Assert.True(padding.Left > 0 && padding.Top > 0 && padding.Right > 0 && padding.Bottom > 0);
        var footerHeight = double.Parse(resources["ToolbarGroupFooterHeight"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var optionsSize = double.Parse(resources["ToolbarGroupOptionsSize"].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(footerHeight < 20);
        Assert.True(optionsSize < footerHeight);
        var groupStyles = styles.Descendants().Where(element => element.Name.LocalName == "Style").ToArray();
        Assert.DoesNotContain(groupStyles, element => ((string?)element.Attribute("Selector"))?.Contains("toolbar-command-group-drag-surface:pointerover", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(groupStyles, element => ((string?)element.Attribute("Selector"))?.Contains("ToolbarCommandGroup.pressed", StringComparison.Ordinal) == true);
        var optionsStyle = Assert.Single(groupStyles, element => (string?)element.Attribute("Selector") == "Button.toolbar-command-group-options");
        Assert.Contains(optionsStyle.Elements(), element => (string?)element.Attribute("Property") == "HorizontalContentAlignment" && (string?)element.Attribute("Value") == "Center");
        Assert.Contains(optionsStyle.Elements(), element => (string?)element.Attribute("Property") == "VerticalContentAlignment" && (string?)element.Attribute("Value") == "Center");

        var window = XDocument.Load(Path.Combine(root, "src", "tndrft.Avalonia", "Views", "MainWindow.axaml"));
        var shell = Assert.Single(window.Root!.Elements(), element => element.Name.LocalName == "Grid");
        Assert.Equal("Auto,Auto,*,Auto", (string?)shell.Attribute("RowDefinitions"));
        Assert.Contains(shell.Elements(), element => element.Name.LocalName == "PanelDivider"
            && (string?)element.Attribute("Grid.Row") == "1");
        Assert.Contains(shell.Elements(), element => element.Name.LocalName == "ContentControl"
            && (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "WorkspaceHostSlot"
            && (string?)element.Attribute("Grid.Row") == "2");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "tndrft.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root is unavailable.");
    }
}
