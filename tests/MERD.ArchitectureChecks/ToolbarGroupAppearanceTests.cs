using System.Xml.Linq;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class ToolbarGroupAppearanceTests
{
    [Fact]
    public void CommandButtonsAreBorderlessWhileEditableFieldsRetainTheirOutline()
    {
        var styles = XDocument.Load(Path.Combine(FindRepositoryRoot(), "src", "MERD.Avalonia", "App.axaml"))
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
        foreach (var selector in new[]
                 {
                     "Button.toolbar:pointerover",
                     "ToggleButton.toolbar:pointerover",
                     "ToggleButton.toolbar:checked"
                 })
        {
            var style = Assert.Single(styles, element => (string?)element.Attribute("Selector") == selector);
            Assert.DoesNotContain(style.Elements(), element => element.Name.LocalName == "Setter"
                && (string?)element.Attribute("Property") is ("BorderBrush" or "BorderThickness"));
            Assert.Contains(style.Elements(), element => element.Name.LocalName == "Setter"
                && (string?)element.Attribute("Property") == "Background"
                && (string?)element.Attribute("Value") == "{DynamicResource SelectionBrush}");
        }

        var editable = Assert.Single(styles, element =>
            (string?)element.Attribute("Selector") == "ComboBox.toolbar-combo");
        Assert.Contains(editable.Elements(), element => element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") == "BorderBrush"
            && (string?)element.Attribute("Value") == "{DynamicResource ControlOutlineBrush}");
    }

    [Fact]
    public void MiniGroupStylesProvideIndependentSurfaceAndSpacing()
    {
        var styles = XDocument.Load(Path.Combine(FindRepositoryRoot(), "src", "MERD.Avalonia", "App.axaml"));
        Assert.Contains(styles.Descendants(), element => element.Name.LocalName == "Thickness"
            && (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))
                == "ToolbarGroupHorizontalMargin"
            && element.Value == "0,0,8,0");
        Assert.Contains(styles.Descendants(), element => element.Name.LocalName == "Thickness"
            && (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))
                == "ToolbarGroupVerticalMargin"
            && element.Value == "0,0,0,8");
        Assert.Contains(styles.Descendants(), element => element.Name.LocalName == "SolidColorBrush"
            && (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))
                == "ToolbarGroupSurfaceBrush");
        var groupStyle = Assert.Single(styles.Descendants(), element => element.Name.LocalName == "Style"
            && (string?)element.Attribute("Selector") == "Border.toolbar-command-group");
        Assert.Contains(groupStyle.Elements(), element => element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") == "Background"
            && (string?)element.Attribute("Value") == "{DynamicResource ToolbarGroupSurfaceBrush}");
        Assert.Contains(groupStyle.Elements(), element => element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") == "BorderBrush"
            && (string?)element.Attribute("Value") == "{DynamicResource ToolbarGroupBorderBrush}");
        var footerStyle = Assert.Single(styles.Descendants(), element => element.Name.LocalName == "Style"
            && (string?)element.Attribute("Selector") == "Grid.toolbar-command-group-footer");
        Assert.Contains(footerStyle.Elements(), element => element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") == "Background"
            && (string?)element.Attribute("Value") == "{DynamicResource ToolbarGroupFooterBrush}");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MERD.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root is unavailable.");
    }
}
