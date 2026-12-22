using Avalonia.Media;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using tndrft.Avalonia.Services;
using tndrft.Avalonia.Docking;
using tndrft.Plugin.UI.Contracts;
using Xunit;

namespace tndrft.ArchitectureChecks;

[Collection("Avalonia application")]
public sealed class ThemeResourceTests : IDisposable
{
    private readonly List<DirectoryInfo> _temporaryDirectories = [];

    public void Dispose()
    {
        foreach (var directory in _temporaryDirectories)
            directory.Delete(recursive: true);
    }

    [Fact]
    public void DesktopThemeUsesCompactDensityAndSharedControlMetrics()
    {
        var application = CreateApplication();
        var fluent = Assert.Single(application.Styles.OfType<FluentTheme>());

        Assert.Equal(DensityStyle.Compact, fluent.DensityStyle);
        Assert.Equal(12d, application.Resources["UiBodyFontSize"]);
        Assert.Equal(23d, application.Resources["UiListRowHeight"]);
        Assert.Equal(23d, application.Resources["UiMenuItemHeight"]);
        Assert.Equal(25d, application.Resources["UiDialogButtonHeight"]);
        Assert.Equal(12d, application.Resources[PluginSemanticResources.BodyFontSize.Name]);
        Assert.Contains("Segoe UI", Assert.IsType<FontFamily>(application.Resources["UiFontFamily"]).ToString());
    }

    [Fact]
    public void PluginSemanticResourcesAreCompleteTypedAndDynamic()
    {
        var application = CreateApplication();
        var control = new SemanticResourceProbe();
        var dynamicKey = new SemanticResourceKey<double>("PluginTestDynamicValue");
        control.Resources[dynamicKey.Name] = 13d;

        SemanticTheme.BindRequired(
            control,
            SemanticResourceProbe.ValueProperty,
            dynamicKey);

        Assert.Equal(13d, control.Value);
        var observedResources = new List<object?>();
        using var subscription = control.GetResourceObservable(dynamicKey.Name)
            .Subscribe(new ResourceObserver(observedResources));
        control.Resources[dynamicKey.Name] = 15d;
        Assert.Equal(15d, Assert.IsType<double>(observedResources[^1]));

        Assert.IsType<double>(application.Resources[PluginSemanticResources.SectionTitleFontSize.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.CompactControlHeight.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.CompactIconSize.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.CompactSpacing.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.StandardSpacing.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.SectionSpacing.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.ListIndent.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.ActionSpacing.Name]);
        Assert.IsType<double>(application.Resources[PluginSemanticResources.PopupListMaxHeight.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.CompactPadding.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.ContentPadding.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.DetailPadding.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.IndentedItemPadding.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.PanelMargin.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.StatusMargin.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.TreeRowMargin.Name]);
        Assert.IsType<Thickness>(application.Resources[PluginSemanticResources.ToolbarButtonPadding.Name]);
        Assert.IsType<CornerRadius>(application.Resources[PluginSemanticResources.ControlCornerRadius.Name]);
    }

    [Fact]
    public void PluginSemanticResourcesRejectMissingAndWrongTypesBeforeBinding()
    {
        _ = CreateApplication();
        var control = new TextBlock();
        var key = PluginSemanticResources.BodyFontSize.Name;
        Assert.Throws<UiThemeContractException>(() => SemanticTheme.BindRequired(
            control, TextBlock.FontSizeProperty, PluginSemanticResources.BodyFontSize));

        control.Resources[key] = "invalid";
        Assert.Throws<UiThemeContractException>((Action)(() =>
            _ = SemanticTheme.Require(control, PluginSemanticResources.BodyFontSize)));
    }

    [Fact]
    public void SharedPluginPanelPrimitivesUseThePublicResourceContract()
    {
        Assert.Throws<UiThemeContractException>(() => new PanelSearchHeader("Dictionary", "Search dictionary"));
        Assert.Throws<UiThemeContractException>(() => new PanelEmptyState());
        Assert.Throws<UiThemeContractException>(() => new PanelLinkButton("Open"));
    }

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
        Assert.Contains(definitions, definition => definition.Key == "ToolbarGroupSurfaceBrush");
        Assert.Contains(definitions, definition => definition.Key == "ToolbarGroupBorderBrush");
        Assert.Contains(definitions, definition => definition.Key == "ToolbarGroupFooterBrush");
        Assert.Contains(definitions, definition => definition.Key == "PageTabBarBrush");
        Assert.Contains(definitions, definition => definition.Key == "ControlOutlineBrush");
        Assert.Contains(definitions, definition => definition.Key == "MenuSeparatorBrush");
        Assert.Contains(definitions, definition => definition.Key == "PanelBorderBrush");
        Assert.Contains(definitions, definition => definition.Key == "PanelDividerBrush");
        Assert.DoesNotContain(definitions, definition => definition.Key is
            "ControlBorderBrush" or "ContentSeparatorBrush" or "WorkspaceDividerBrush");
    }

    [Fact]
    public Task BlueThemeAppliesXpColorRolesAndRestoresAfterRestart() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-blue-theme-");
        try
        {
            var settings = Path.Combine(directory.FullName, "ui-settings.json");
            var application = CreateApplication();
            var service = new UiThemeService(application.Resources, settings);
            var blue = service.RequireProfile(ThemeProfileStore.BlueId).Profile.CoreColors;

            Assert.Equal(UiThemeService.ColorDefinitions.Select(definition => definition.Key).Order(), blue.Keys.Order());
            Assert.Equal("#ECE9D8", blue["CommandBarBrush"]);
            Assert.Equal("#7F9DB9", blue["ControlOutlineBrush"]);
            Assert.Equal("#316AC5", blue["SelectionBrush"]);
            Assert.Equal("#FFFFFF", blue["PageBrush"]);

            service.ApplyProfileInMemory(service.RequireProfile(ThemeProfileStore.BlueId).Profile);

            Assert.Equal(ThemeProfileStore.BlueId, service.CurrentThemeId);
            Assert.Equal(Color.Parse("#316AC5"), Assert.IsType<SolidColorBrush>(
                application.Resources["SelectionBrush"]).Color);

            service.ApplyProfileInMemory(service.RequireProfile(ThemeProfileStore.ClassicId).Profile);
            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
            service.ApplyProfileInMemory(service.RequireProfile(ThemeProfileStore.BlueId).Profile);

            var savedApplication = CreateApplication();
            var saved = new UiThemeService(savedApplication.Resources, settings);
            await saved.ApplyProfileAsync(ThemeProfileStore.BlueId);
            using (var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(settings)))
                Assert.Equal(ThemeProfileStore.BlueId, json.RootElement.GetProperty("ActiveThemeId").GetString());

            var restoredApplication = CreateApplication();
            var restored = new UiThemeService(restoredApplication.Resources, settings);
            await restored.ApplyStoredThemeAsync();
            Assert.Equal(ThemeProfileStore.BlueId, restored.CurrentThemeId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    });

    [Fact]
    public void ToolbarGroupColorsCanBeCustomizedIndependently()
    {
        var application = CreateApplication();
        var service = new UiThemeService(application.Resources, CreateThemePath());
        var profile = service.CreateProfile(ThemeProfileStore.ClassicId, "Toolbar colors");
        var colors = profile.CoreColors;
        colors["ToolbarGroupSurfaceBrush"] = "#123456";
        colors["ToolbarGroupBorderBrush"] = "#234567";
        colors["ToolbarGroupFooterBrush"] = "#345678";

        service.ApplyProfileInMemory(profile);

        Assert.Equal(Color.Parse("#123456"), Assert.IsType<SolidColorBrush>(
            application.Resources["ToolbarGroupSurfaceBrush"]).Color);
        Assert.Equal(Color.Parse("#234567"), Assert.IsType<SolidColorBrush>(
            application.Resources["ToolbarGroupBorderBrush"]).Color);
        Assert.Equal(Color.Parse("#345678"), Assert.IsType<SolidColorBrush>(
            application.Resources["ToolbarGroupFooterBrush"]).Color);
        Assert.NotEqual(Color.Parse("#123456"), Assert.IsType<SolidColorBrush>(
            application.Resources["CommandBarBrush"]).Color);
    }

    [Fact]
    public void ColorPreviewChangesResourcesWithoutSavingAndRestoresTheActiveTheme()
    {
        var application = CreateApplication();
        var settingsPath = CreateThemePath();
        var service = new UiThemeService(application.Resources, settingsPath);
        service.ApplyProfileInMemory(service.RequireProfile(ThemeProfileStore.ClassicId).Profile);
        var original = Assert.IsType<SolidColorBrush>(application.Resources["MenuBarBrush"]).Color;
        var draft = service.CreateProfile(ThemeProfileStore.ClassicId, "Preview");
        draft.CoreColors["MenuBarBrush"] = "#123456";
        draft.PluginColors["absent.plugin"] = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
        {
            ["surface"] = new(StringComparer.Ordinal) { ["color"] = "#654321" }
        };

        service.PreviewProfile(draft);

        Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
        Assert.Equal(Color.Parse("#123456"), Assert.IsType<SolidColorBrush>(
            application.Resources["MenuBarBrush"]).Color);
        Assert.Equal("#654321", service.GetResolvedPluginColors()["absent.plugin"]["surface"]["color"]);
        Assert.False(File.Exists(settingsPath));

        service.CancelPreview();

        Assert.Equal(original, Assert.IsType<SolidColorBrush>(application.Resources["MenuBarBrush"]).Color);
        Assert.Empty(service.GetResolvedPluginColors());
        Assert.False(File.Exists(settingsPath));
    }

    [Fact]
    public Task SavedCustomizedPaletteWithoutToolbarGroupColorsUsesNewDefaults() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-toolbar-colors-");
        try
        {
            var settings = Path.Combine(directory.FullName, "ui-settings.json");
            await File.WriteAllTextAsync(settings, """
                {"SchemaVersion":3,"Theme":"Customized","CustomizedColors":{"CommandBarBrush":"#123456"}}
                """);
            var application = CreateApplication();
            var service = new UiThemeService(application.Resources, settings);

            await service.ApplyStoredThemeAsync();

            var customized = service.RequireProfile("custom").Profile.CoreColors;
            Assert.Equal("#123456", customized["CommandBarBrush"]);
            foreach (string key in ToolbarGroupColorKeys)
                Assert.Equal(service.RequireProfile(ThemeProfileStore.ClassicId).Profile.CoreColors[key], customized[key]);
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    });

    [Fact]
    public void ThemeResourceContractAcceptsCompiledBrushesAndMakesThemMutable()
    {
        var application = CreateApplication();
        Assert.True(application.Resources.TryGetResource("WindowBackgroundBrush", null, out var initial));
        Assert.IsAssignableFrom<ISolidColorBrush>(initial);
        Assert.Equal("ImmutableSolidColorBrush", initial!.GetType().Name);
        Assert.IsNotType<SolidColorBrush>(initial);

        var service = new UiThemeService(application.Resources, CreateThemePath());
        var profile = service.CreateProfile(ThemeProfileStore.ClassicId, "Mutable colors") with
        {
            CoreColors = CreatePalette("#123456")
        };
        service.ApplyProfileInMemory(profile);

        var updated = application.Resources["WindowBackgroundBrush"];
        var mutable = Assert.IsType<SolidColorBrush>(updated);
        Assert.Equal(Color.Parse("#123456"), mutable.Color);

        profile.CoreColors["WindowBackgroundBrush"] = "#654321";
        service.ApplyProfileInMemory(profile);
        Assert.Equal(Color.Parse("#654321"), Assert.IsType<SolidColorBrush>(
            application.Resources["WindowBackgroundBrush"]).Color);
    }

    [Fact]
    public void SelectedPanelTabUsesTheThemeAccentInsteadOfBodyTextColor()
    {
        var application = CreateApplication();
        var service = new UiThemeService(application.Resources, CreateThemePath());
        var palette = CreatePalette("#111111");
        palette["SelectionBrush"] = "#315F8F";
        palette["PanelTabAccentBrush"] = "#316AC5";
        palette["TextBrush"] = "#202020";

        var profile = service.CreateProfile(ThemeProfileStore.ClassicId, "Panel tabs") with { CoreColors = palette };
        service.ApplyProfileInMemory(profile);

        Assert.Equal(Color.Parse("#316AC5"), Assert.IsType<SolidColorBrush>(
            application.Resources["DockTabActiveForegroundBrush"]).Color);
        Assert.Equal(Color.Parse("#316AC5"), Assert.IsType<SolidColorBrush>(
            application.Resources["DockTabActiveIndicatorBrush"]).Color);
        Assert.Equal(Color.Parse("#315F8F"), Assert.IsType<SolidColorBrush>(
            application.Resources["DockThemeAccentBrush"]).Color);
        Assert.Equal(Color.Parse("#202020"), Assert.IsType<SolidColorBrush>(
            application.Resources["DockThemeForegroundBrush"]).Color);
    }

    [Fact]
    public void ToolbarDragPreviewHasDistinctSemanticOpacities()
    {
        var application = CreateApplication();
        var sourceOpacity = Assert.IsType<double>(application.Resources["ToolbarDragSourceOpacity"]);
        var ghostOpacity = Assert.IsType<double>(application.Resources["ToolbarDragGhostOpacity"]);
        Assert.InRange(sourceOpacity, 0.01, 0.49);
        Assert.InRange(ghostOpacity, 0.5, 1);
    }

    [Fact]
    public void PanelDividerHasOneLogicalPixelAndExplicitOrientationAndExtent()
    {
        _ = CreateApplication();
        var divider = new PanelDivider();
        divider.Measure(new Size(100, 100));
        Assert.Equal(1, divider.DesiredSize.Height);
        Assert.Equal(PanelDividerExtent.Full, divider.Extent);

        divider.Orientation = Orientation.Vertical;
        divider.Extent = PanelDividerExtent.Inset;
        divider.Inset = 6;
        divider.Measure(new Size(100, 100));
        Assert.Equal(1, divider.DesiredSize.Width);
        Assert.Equal(6, divider.Inset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidThemeResourceFailsWithoutMutatingEarlierResources(bool wrongType)
    {
        var application = CreateApplication();
        var service = new UiThemeService(application.Resources, CreateThemePath());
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
                service.ApplyProfileInMemory(service.RequireProfile(ThemeProfileStore.BlueId).Profile));
            Assert.Same(firstBrush, application.Resources["WindowBackgroundBrush"]);
            Assert.Equal("ImmutableSolidColorBrush", firstBrush!.GetType().Name);
        }
        finally
        {
            application.Resources[invalidKey] = original;
        }
    }

    private static readonly string[] ToolbarGroupColorKeys =
        ["ToolbarGroupSurfaceBrush", "ToolbarGroupBorderBrush", "ToolbarGroupFooterBrush"];

    private static Dictionary<string, string> CreatePalette(string color)
        => UiThemeService.ColorDefinitions.ToDictionary(
            definition => definition.Key,
            _ => color,
            StringComparer.Ordinal);

    private static tndrft.Avalonia.App CreateApplication()
    {
        var application = new tndrft.Avalonia.App();
        application.Initialize();
        return application;
    }

    private string CreateThemePath()
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-theme-");
        _temporaryDirectories.Add(directory);
        return Path.Combine(directory.FullName, "ui-settings.json");
    }

    private sealed class SemanticResourceProbe : Control
    {
        public static readonly StyledProperty<double> ValueProperty =
            AvaloniaProperty.Register<SemanticResourceProbe, double>(nameof(Value));

        public double Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }
    }

    private sealed class ResourceObserver(List<object?> values) : IObserver<object?>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error) => throw error;

        public void OnNext(object? value) => values.Add(value);
    }
}
