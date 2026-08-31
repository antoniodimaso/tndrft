using System.Collections.Immutable;
using Avalonia.Media;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class PluginThemePersistenceTests
{
    [Fact]
    public async Task LegacyColorsMigrateThroughGenericHostAndPluginAliases()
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
                metadata, PluginOrigin.Native, PluginState.Active, true, true, ["panels"], directory)
            { LoadOrder = 1 });
            service.ConfigurePluginAppearances(registry, catalog);

            var core = service.GetCustomizedColors();
            Assert.Equal("#112233", core["MenuBarBrush"]);
            Assert.Equal("#112233", core["CommandBarBrush"]);
            Assert.Equal("#112233", core["PageTabBarBrush"]);
            Assert.Equal("#445566", core["ControlBorderBrush"]);
            Assert.Equal("#445566", core["ContentSeparatorBrush"]);
            Assert.Equal("#445566", core["WorkspaceDividerBrush"]);

            var plugin = service.GetCustomizedPluginColors();
            Assert.Equal("#778899", plugin[metadata.Id]["navigator"][PluginThemeSlots.Background]);
            Assert.Equal("#AABBCC", plugin[metadata.Id]["navigator"][PluginThemeSlots.Text]);

            Assert.True(service.CaptureSnapshot().PluginColors.ContainsKey("missing.plugin"));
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
                        PluginThemeSlots.Background, "Background", "Content", PluginThemeRole.Background,
                        LegacyKeys: ImmutableArray.Create("PanelBrush")),
                    new PluginThemeColorSlot(
                        PluginThemeSlots.Text, "Text", "Content", PluginThemeRole.Text,
                        LegacyKeys: ImmutableArray.Create("PanelTextBrush"))
                ]));
        }
    }

    private sealed class CatalogFake(params PluginCatalogEntry[] entries) : IPluginCatalog
    {
        public IReadOnlyList<PluginCatalogEntry> Entries { get; } = entries;
        public Task SetEnabledAsync(string pluginId, bool enabled, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task SetLoadOrderAsync(IReadOnlyList<string> orderedPluginIds, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public void Dispose() { }
    }
}
