using Avalonia.Media;
using MERD.Avalonia.Services;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class ThemeResourceTests
{
    [Fact]
    public void HostThemeCatalogContainsOnlyHostOwnedSemanticColors()
    {
        var definitions = UiThemeService.ColorDefinitions;
        Assert.DoesNotContain(definitions, definition =>
            definition.Label.Contains("Navigator", StringComparison.OrdinalIgnoreCase)
            || definition.Label.Contains("Chapters and pages", StringComparison.OrdinalIgnoreCase)
            || definition.Group.Contains("Navigator", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(definitions, definition => definition.Key == "MenuBarBrush");
        Assert.Contains(definitions, definition => definition.Key == "CommandBarBrush");
        Assert.Contains(definitions, definition => definition.Key == "PageTabBarBrush");
        Assert.Contains(definitions, definition => definition.Key == "ControlBorderBrush");
        Assert.Contains(definitions, definition => definition.Key == "ContentSeparatorBrush");
        Assert.Contains(definitions, definition => definition.Key == "WorkspaceDividerBrush");
    }

    [Fact]
    public void ThemeResourceContractAcceptsCompiledBrushesAndMakesThemMutable()
    {
        var application = CreateApplication();
        Assert.True(application.Resources.TryGetResource("WindowBackgroundBrush", null, out var initial));
        Assert.IsAssignableFrom<ISolidColorBrush>(initial);
        Assert.Equal("ImmutableSolidColorBrush", initial!.GetType().Name);
        Assert.IsNotType<SolidColorBrush>(initial);

        var service = new UiThemeService(application.Resources);
        service.PreviewCustomized(CreatePalette("#123456"));

        var updated = application.Resources["WindowBackgroundBrush"];
        var mutable = Assert.IsType<SolidColorBrush>(updated);
        Assert.Equal(Color.Parse("#123456"), mutable.Color);

        service.PreviewCustomizedColor("WindowBackgroundBrush", "#654321");
        Assert.Equal(Color.Parse("#654321"), Assert.IsType<SolidColorBrush>(
            application.Resources["WindowBackgroundBrush"]).Color);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidThemeResourceFailsWithoutMutatingEarlierResources(bool wrongType)
    {
        var application = CreateApplication();
        var service = new UiThemeService(application.Resources);
        var firstBrush = application.Resources["WindowBackgroundBrush"];
        const string invalidKey = "DefaultHighlightBrush";
        var original = application.Resources[invalidKey];

        try
        {
            if (wrongType)
            {
                application.Resources[invalidKey] = "not a brush";
            }
            else
            {
                application.Resources.Remove(invalidKey);
            }

            Assert.Throws<ThemeContractException>(() =>
                service.PreviewCustomized(CreatePalette("#123456")));
            Assert.Same(firstBrush, application.Resources["WindowBackgroundBrush"]);
            Assert.Equal("ImmutableSolidColorBrush", firstBrush!.GetType().Name);
        }
        finally
        {
            application.Resources[invalidKey] = original;
        }
    }

    private static Dictionary<string, string> CreatePalette(string color)
        => UiThemeService.ColorDefinitions.ToDictionary(
            definition => definition.Key,
            _ => color,
            StringComparer.Ordinal);

    private static MERD.Avalonia.App CreateApplication()
    {
        var application = new MERD.Avalonia.App();
        application.Initialize();
        return application;
    }
}
