using System.Xml.Linq;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class ToolbarTextCompositionTests
{
    [Fact]
    public void TextGroupOwnsFontSizeAndColorCommandsInTwoRows()
    {
        var root = FindRepositoryRoot();
        var window = XDocument.Load(Path.Combine(root, "src", "tndrft.Avalonia", "Views", "MainWindow.axaml"));
        XNamespace docking = "using:tndrft.Avalonia.Docking";
        var groups = window.Descendants().Where(element => element.Name.LocalName == "ToolbarCommandGroup").ToArray();
        var groupIds = groups.Select(element => (string?)element.Attribute("GroupId") ?? string.Empty).ToArray();

        Assert.Equal(
            [
                "tndrft.core.toolbar.paragraphs",
                "tndrft.core.toolbar.text",
                "tndrft.core.toolbar.alignment",
                "tndrft.core.toolbar.lists"
            ],
            groupIds);
        Assert.DoesNotContain(groupIds, id => id == "tndrft.core.toolbar.colors");

        var textGroup = Assert.Single(groups, element => (string?)element.Attribute("GroupId") == "tndrft.core.toolbar.text");
        var names = textGroup.Descendants()
            .Select(element => (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")))
            .Where(name => name is not null)
            .Select(name => name!)
            .ToArray();
        Assert.Equal(
            ["FontFamilyBox", "FontSizeBox", "TextColorSwatch", "TextColorPicker", "HighlightColorSwatch", "HighlightColorPicker"],
            names);

        var layout = Assert.Single(textGroup.Descendants(), element => element.Name.LocalName == "ToolbarCommandLayout");
        var commandGrid = Assert.Single(layout.Elements(), element => element.Name.LocalName == "Grid");
        Assert.Equal("Large", (string?)commandGrid.Attribute(docking + "ToolbarCommandLayout.CommandLayout"));
        Assert.Equal("Auto,Auto", (string?)commandGrid.Attribute("RowDefinitions"));
        var commandRows = commandGrid.Elements().Where(element => element.Name.LocalName == "StackPanel").ToArray();
        Assert.Contains(commandRows, element => (string?)element.Attribute("Orientation") == "Horizontal"
            && (string?)element.Attribute("Grid.Row") == "1");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "tndrft.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root is unavailable.");
    }
}
