using System.Text.Json;
using Avalonia.Media;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;
using Xunit;

namespace MERD.ArchitectureChecks;

[Collection("Avalonia application")]
public sealed class PluginThemePersistenceTests
{
    [Fact]
    public async Task BluePresetPropagatesSemanticColorsToPluginPanels()
    {
        var directory = Directory.CreateTempSubdirectory("merd-blue-plugin-theme-");
        try
        {
            var application = new MERD.Avalonia.App();
            application.Initialize();
            var service = new UiThemeService(application.Resources, Path.Combine(directory.FullName, "ui-settings.json"));
            var registry = new PluginRegistry();
            var metadata = new PluginMetadata("fixture.navigation", "Navigation fixture", "tests", new Version(1, 0));
            registry.Register(metadata, PluginOrigin.Native, directory.FullName, ["panels"], new AppearanceProvider());
            registry.Seal();
            using var catalog = new CatalogFake(new PluginCatalogEntry(
                metadata, PluginOrigin.Native, PluginState.Active, true, true, ["panels"], directory.FullName));
            service.ConfigurePluginAppearances(registry, catalog);

            await service.ApplyAsync(UiTheme.Blue, persist: false);

            var colors = service.GetResolvedPluginColors()[metadata.Id]["navigator"];
            Assert.Equal("#000000", colors[PluginThemeSlots.Text]);
            Assert.Equal("#316AC5", colors[PluginThemeSlots.Accent]);
            Assert.Equal("#C7C5B2", colors[PluginThemeSlots.Divider]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PreviousAppearanceSchemaResetsAtomicallyToModern()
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

            var application = new MERD.Avalonia.App();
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

            var core = service.GetCustomizedColors();
            Assert.Equal(UiTheme.Modern, service.CurrentTheme);
            Assert.False(service.HasCustomizedPalette);
            Assert.Equal(UiThemeService.GetModernColors(), core);

            var plugin = service.GetCustomizedPluginColors();
            Assert.Equal(UiThemeService.GetModernColors()["SurfaceBrush"],
                plugin[metadata.Id]["navigator"][PluginThemeSlots.Background]);
            Assert.Equal(UiThemeService.GetModernColors()["PanelDividerBrush"],
                plugin[metadata.Id]["navigator"][PluginThemeSlots.Divider]);

            using var persisted = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            Assert.Equal(3, persisted.RootElement.GetProperty("SchemaVersion").GetInt32());
            Assert.Equal("Modern", persisted.RootElement.GetProperty("Theme").GetString());
            Assert.Empty(persisted.RootElement.GetProperty("PluginColors").EnumerateObject());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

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
