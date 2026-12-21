using System.Xml.Linq;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class MenuAppearanceTests
{
    [Fact]
    public void MenusUseFluentSelectionWhileToolbarKeepsAccent()
    {
        var styles = XDocument.Load(Path.Combine(FindRepositoryRoot(), "src", "tndrft.Avalonia", "App.axaml"))
            .Descendants()
            .Where(element => element.Name.LocalName == "Style")
            .ToArray();

        Assert.DoesNotContain(styles, style =>
            ((string?)style.Attribute("Selector"))?.Contains("MenuItem", StringComparison.Ordinal) == true
            && style.Elements().Any(setter =>
                setter.Name.LocalName == "Setter"
                && (string?)setter.Attribute("Property") is "Background" or "Foreground"
                && (string?)setter.Attribute("Value") is
                    "{DynamicResource SelectionBrush}" or "{DynamicResource SelectionTextBrush}"));

        var toolbarSelection = Assert.Single(styles, style =>
            (string?)style.Attribute("Selector") == "ToggleButton.toolbar:checked");
        Assert.Contains(toolbarSelection.Elements(), setter =>
            setter.Name.LocalName == "Setter"
            && (string?)setter.Attribute("Property") == "Background"
            && (string?)setter.Attribute("Value") == "{DynamicResource SelectionBrush}");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "tndrft.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root is unavailable.");
    }
}
