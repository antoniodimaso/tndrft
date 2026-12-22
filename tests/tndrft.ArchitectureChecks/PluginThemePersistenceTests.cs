using System.Text.Json;
using Avalonia.Media;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using tndrft.Plugin.SDK;
using Xunit;

namespace tndrft.ArchitectureChecks;

[Collection("Avalonia application")]
public sealed class PluginThemePersistenceTests
{
    [Fact]
    public Task BluePresetPropagatesSemanticColorsToPluginPanels() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-blue-plugin-theme-");
        try
        {
            var application = new tndrft.Avalonia.App();
            application.Initialize();
            var service = new UiThemeService(application.Resources, Path.Combine(directory.FullName, "ui-settings.json"));
            var registry = new PluginRegistry();
            var metadata = new PluginMetadata("fixture.navigation", "Navigation fixture", "tests", new Version(1, 0));
            registry.Register(metadata, PluginOrigin.Native, directory.FullName, ["panels"], new AppearanceProvider());
            registry.Seal();
            using var catalog = new CatalogFake(new PluginCatalogEntry(
                metadata, PluginOrigin.Native, PluginState.Active, true, true, ["panels"], directory.FullName));
            service.ConfigurePluginAppearances(registry, catalog);

            await service.ApplyProfileAsync(ThemeProfileStore.BlueId);

            var colors = service.GetResolvedPluginColors()[metadata.Id]["navigator"];
            Assert.Equal("#000000", colors[PluginThemeSlots.Text]);
            Assert.Equal("#316AC5", colors[PluginThemeSlots.Accent]);
            Assert.Equal("#B8B7A8", colors[PluginThemeSlots.Divider]);

            var draft = service.CreateProfile(ThemeProfileStore.BlueId, "Preview");
            draft.CoreColors["SelectionBrush"] = "#AABBCC";
            service.PreviewProfile(draft);
            Assert.Equal("#AABBCC", service.GetResolvedPluginColors()[metadata.Id]["navigator"][PluginThemeSlots.Accent]);
            Assert.Equal("#AABBCC", service.GetResolvedPluginPalette(metadata.Id, "navigator").Colors[PluginThemeSlots.Accent]);
            service.CancelPreview();
            Assert.Equal("#316AC5", service.GetResolvedPluginPalette(metadata.Id, "navigator").Colors[PluginThemeSlots.Accent]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    });

    [Fact]
    public Task PreviousAppearanceSchemaResetsAtomicallyToModern() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Path.Combine(Path.GetTempPath(), $"theme-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "ui-settings.json");
            await File.WriteAllTextAsync(path, """
                {
                  "Theme": "Customized",
                  "CustomizedColors": {
                    "ChromeBrush": "#112233",
                    "BorderBrush": "#445566",
                    "PanelBrush": "#778899",
                    "PanelTextBrush": "#AABBCC"
                  },
                  "PluginColors": {
                    "missing.plugin": {
                      "missing.surface": { "background": "#010203" }
                    }
                  }
                }
                """);

            var application = new tndrft.Avalonia.App();
            application.Initialize();
            var service = new UiThemeService(application.Resources, path);
            await service.ApplyStoredThemeAsync();

            var registry = new PluginRegistry();
            var metadata = new PluginMetadata("fixture.navigation", "Navigation fixture", "tests", new Version(1, 0));
            registry.Register(metadata, PluginOrigin.Native, directory, ["panels"], new AppearanceProvider());
            registry.Seal();
            using var catalog = new CatalogFake(new PluginCatalogEntry(
                metadata, PluginOrigin.Native, PluginState.Active, true, true, ["panels"], directory));
            service.ConfigurePluginAppearances(registry, catalog);

            var core = service.RequireProfile(ThemeProfileStore.ClassicId).Profile.CoreColors;
            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
            Assert.DoesNotContain(service.ThemeProfiles, entry => !entry.IsBuiltIn);

            var plugin = service.GetResolvedPluginColors();
            Assert.Equal(core["SurfaceBrush"],
                plugin[metadata.Id]["navigator"][PluginThemeSlots.Background]);
            Assert.Equal(core["PanelDividerBrush"],
                plugin[metadata.Id]["navigator"][PluginThemeSlots.Divider]);

            using var persisted = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            Assert.Equal(4, persisted.RootElement.GetProperty("SchemaVersion").GetInt32());
            Assert.Equal(ThemeProfileStore.ClassicId, persisted.RootElement.GetProperty("ActiveThemeId").GetString());
            Assert.False(persisted.RootElement.TryGetProperty("PluginColors", out _));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    });

    private sealed class AppearanceProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
        {
            registry.AddPanel(new HostPanelContribution("navigator", "Navigation", HostPanelPlacement.Left, 260));
            registry.AddAppearance(new HostAppearanceContribution(
                "fixture.navigation.appearance",
                "Navigation",
                PluginAppearanceSurfaceKind.Panel,
                "navigator",
                [
                    new PluginThemeColorSlot(
                        PluginThemeSlots.Background, "Background", "Content", PluginThemeRole.Background),
                    new PluginThemeColorSlot(
                        PluginThemeSlots.Text, "Text", "Content", PluginThemeRole.Text)
                ]));
        }
    }

    private sealed class CatalogFake(params PluginCatalogEntry[] entries) : IPluginCatalog
    {
        public IReadOnlyList<PluginCatalogEntry> Entries { get; } = entries;
        public Task SetEnabledAsync(string pluginId, bool enabled, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public void Dispose() { }
    }
}
