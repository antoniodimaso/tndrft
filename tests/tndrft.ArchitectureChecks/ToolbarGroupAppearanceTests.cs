using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Xml.Linq;
using tndrft.Avalonia.Docking;
using tndrft.Extensibility.Contributions;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class ToolbarGroupAppearanceTests
{
    [Fact]
    public void CommandButtonsAreBorderlessWhileEditableFieldsRetainTheirOutline()
    {
        var styles = XDocument.Load(Path.Combine(FindRepositoryRoot(), "src", "tndrft.Avalonia", "App.axaml"))
            .Descendants()
            .Where(element => element.Name.LocalName == "Style")
            .ToArray();
        foreach (var selector in new[]
                 {
                     "Button.toolbar",
                     "ToggleButton.toolbar",
                     "Button.toolbar-command-group-options, Button.toolbar-page-button"
                 })
        {
            var style = Assert.Single(styles, element => (string?)element.Attribute("Selector") == selector);
            var setters = style.Elements().Where(element => element.Name.LocalName == "Setter").ToArray();
            Assert.Contains(setters, setter => (string?)setter.Attribute("Property") == "BorderThickness"
                && (string?)setter.Attribute("Value") == "0");
            Assert.DoesNotContain(setters, setter => (string?)setter.Attribute("Property") == "BorderBrush");
            Assert.Contains(setters, setter => (string?)setter.Attribute("Property") == "Background"
                && (string?)setter.Attribute("Value") == "{DynamicResource TransparentBrush}");
        }

        var editable = Assert.Single(styles, element =>
            (string?)element.Attribute("Selector") == "ComboBox.toolbar-combo");
        Assert.Contains(editable.Elements(), element => element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") == "BorderBrush"
            && (string?)element.Attribute("Value") == "{DynamicResource ControlOutlineBrush}");
    }

    [Fact]
    public void MiniGroupsKeepIntrinsicSizingAndOrientationSpecificSpacing()
    {
        var narrow = CreateGroup("narrow", 32);
        var wide = CreateGroup("wide", 120);
        Assert.True(double.IsNaN(narrow.Width));
        Assert.True(double.IsNaN(wide.Width));
        Assert.True(double.IsNaN(narrow.Height));
        Assert.True(double.IsNaN(wide.Height));
        var styles = XDocument.Load(Path.Combine(FindRepositoryRoot(), "src", "tndrft.Avalonia", "App.axaml"));
        Assert.Contains(styles.Descendants(), element => element.Name.LocalName == "Thickness"
            && (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))
                == "ToolbarGroupHorizontalMargin"
            && element.Value == "0,0,6,0");
        Assert.Contains(styles.Descendants(), element => element.Name.LocalName == "Thickness"
            && (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))
                == "ToolbarGroupVerticalMargin"
            && element.Value == "0,0,0,6");
        Assert.Contains(styles.Descendants(), element => element.Name.LocalName == "SolidColorBrush"
            && (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))
                == "ToolbarGroupSurfaceBrush");
        narrow.ApplyOrientation(Orientation.Vertical, 220);
        Assert.Contains("vertical", narrow.Classes);
    }

    private static ToolbarCommandGroup CreateGroup(string id, double commandWidth)
    {
        var layout = new ToolbarCommandLayout
        {
            LaneExtent = 30,
            CompactMinimumWidth = 32,
            LargeMinimumWidth = 56,
            LargeMinimumDepth = 60,
            WideMinimumWidth = 96,
            WideMaximumWidth = 180,
            CommandSpacing = 2
        };
        var button = new Button
        {
            Classes = { "toolbar" },
            Width = commandWidth,
            Content = id
        };
        ToolbarCommandLayout.SetCommandLayout(button, HostToolbarButtonLayout.Compact);
        layout.Children.Add(button);
        var group = new ToolbarCommandGroup
        {
            GroupId = id,
            Title = id,
            Child = layout
        };
        group.InitializeChrome();
        var chrome = Assert.Single(Assert.IsType<Grid>(group.Child).Children.OfType<Grid>());
        Assert.Single(chrome.Children.OfType<Border>()).Padding = new Thickness(4, 0);
        Assert.Single(chrome.Children.OfType<Grid>()).Height = 20;
        return group;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "tndrft.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root is unavailable.");
    }
}
