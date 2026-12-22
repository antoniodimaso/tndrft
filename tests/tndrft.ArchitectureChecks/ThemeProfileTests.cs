using System.Text.Json;
using Avalonia.Media;
using Avalonia.Threading;
using tndrft.Avalonia.Services;
using Xunit;

namespace tndrft.ArchitectureChecks;

[Collection("Avalonia application")]
public sealed class ThemeProfileTests
{
    [Fact]
    public void ResolvedPaletteKeepsItsOwnColorsWhenTheDraftChanges()
    {
        var draft = ThemeProfileStore.ReadBuiltIn("classic.json", ThemeProfileStore.ClassicId);
        draft.CoreColors["SelectionBrush"] = "#abcdef";
        var palette = ThemePaletteResolver.Resolve(draft, "Inter", 5);

        draft.CoreColors["SelectionBrush"] = "#123456";

        Assert.Equal("#ABCDEF", palette.CoreColors["SelectionBrush"]);
        Assert.Equal("#ABCDEF", ThemePaletteResolver.CreateEditorPalette(palette.CoreColors)["accent"]);
        Assert.Equal("Inter", palette.FontFamily);
        Assert.Equal(5, palette.CornerRadius);
    }

    [Fact]
    public async Task BuiltInThemesUseTheSameCompleteReadOnlySchemaAsPersonalThemes()
    {
        var directory = Directory.CreateTempSubdirectory("theme-schema-");
        try
        {
            var store = new ThemeProfileStore(directory.FullName);
            var classic = store.Require(ThemeProfileStore.ClassicId);
            var blue = store.Require(ThemeProfileStore.BlueId);
            Assert.True(classic.IsBuiltIn);
            Assert.True(blue.IsBuiltIn);
            Assert.Equal(UiThemeService.ColorDefinitions.Count, classic.Profile.CoreColors.Count);
            Assert.Equal(UiThemeService.ColorDefinitions.Count, blue.Profile.CoreColors.Count);
            await Assert.ThrowsAsync<ThemeValidationException>(() => store.SaveAsync(classic.Profile));
            await Assert.ThrowsAsync<ThemeValidationException>(() => store.DeleteAsync(blue.Profile.Id));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task InvalidImportDoesNotChangeTheCatalogOrActiveTheme()
    {
        var directory = Directory.CreateTempSubdirectory("theme-import-");
        try
        {
            var settingsPath = Path.Combine(directory.FullName, "ui-settings.json");
            var inputPath = Path.Combine(directory.FullName, "invalid.json");
            await File.WriteAllTextAsync(inputPath, """{"schemaVersion":1,"id":"broken"}""");
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, settingsPath);
            var count = service.ThemeProfiles.Count;
            await Assert.ThrowsAsync<ThemeValidationException>(() => service.ImportProfileAsync(inputPath));
            Assert.Equal(count, service.ThemeProfiles.Count);
            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
            Assert.False(File.Exists(settingsPath));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task OversizedAndNonColorThemeFieldsAreRejected()
    {
        var directory = Directory.CreateTempSubdirectory("theme-bounds-");
        try
        {
            var store = new ThemeProfileStore(Path.Combine(directory.FullName, "Themes"));
            var input = Path.Combine(directory.FullName, "input.json");
            await File.WriteAllBytesAsync(input, new byte[1024 * 1024 + 1]);
            await Assert.ThrowsAsync<ThemeValidationException>(() => store.ImportAsync(input));

            await store.ExportAsync(ThemeProfileStore.ClassicId, input);
            var json = await File.ReadAllTextAsync(input);
            await File.WriteAllTextAsync(input, json.Replace("\"name\": \"Classic\"",
                "\"name\": \"Classic\", \"fontSize\": 14", StringComparison.Ordinal));
            await Assert.ThrowsAsync<ThemeValidationException>(() => store.ImportAsync(input));
            Assert.Equal(2, store.Entries.Count);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public Task SavingAProfileDoesNotActivateItUntilApply() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("theme-selection-");
        try
        {
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, Path.Combine(directory.FullName, "ui-settings.json"));
            var personal = service.CreateProfile(ThemeProfileStore.BlueId, "Personal Blue");
            await service.SaveProfileAsync(personal);
            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);

            await service.ApplyProfileAsync(personal.Id);
            Assert.Equal(personal.Id, service.CurrentThemeId);
        }
        finally { directory.Delete(recursive: true); }
    });

    [Fact]
    public async Task ImportCollisionCopiesAndMissingBaseRebasesWithoutChangingColors()
    {
        var directory = Directory.CreateTempSubdirectory("theme-copy-");
        try
        {
            var store = new ThemeProfileStore(Path.Combine(directory.FullName, "Themes"));
            var sourcePath = Path.Combine(directory.FullName, "export.json");
            await store.ExportAsync(ThemeProfileStore.BlueId, sourcePath);
            var duplicate = await store.ImportAsync(sourcePath);
            Assert.NotEqual(ThemeProfileStore.BlueId, duplicate.Profile.Id);
            Assert.Null(duplicate.MissingBaseId);
            Assert.Equal(store.Require(ThemeProfileStore.BlueId).Profile.CoreColors, duplicate.Profile.CoreColors);

            var missingBase = duplicate.Profile with { Id = "imported", BaseThemeId = "absent-theme" };
            await File.WriteAllTextAsync(sourcePath, JsonSerializer.Serialize(missingBase));
            var result = await store.ImportAsync(sourcePath);
            Assert.Equal("absent-theme", result.MissingBaseId);
            Assert.Equal(ThemeProfileStore.ClassicId, result.Profile.BaseThemeId);
            Assert.Equal(missingBase.CoreColors, result.Profile.CoreColors);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task DeletingBaseReassignsDependentsWithoutChangingTheirPalette()
    {
        var directory = Directory.CreateTempSubdirectory("theme-base-");
        try
        {
            var store = new ThemeProfileStore(directory.FullName);
            var first = store.Duplicate(ThemeProfileStore.BlueId, "First");
            await store.SaveAsync(first);
            var dependent = store.Duplicate(first.Id, "Dependent");
            dependent.CoreColors["WindowBackgroundBrush"] = "#123456";
            await store.SaveAsync(dependent);

            await store.DeleteAsync(first.Id);

            var persisted = store.Require(dependent.Id).Profile;
            Assert.Equal(ThemeProfileStore.ClassicId, persisted.BaseThemeId);
            Assert.Equal("#123456", persisted.CoreColors["WindowBackgroundBrush"]);
            var reopened = new ThemeProfileStore(directory.FullName);
            await reopened.LoadAsync();
            Assert.Equal(ThemeProfileStore.ClassicId, reopened.Require(dependent.Id).Profile.BaseThemeId);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public Task DeletingActiveProfileSwitchesToClassicAndPersistsTheSelection() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("theme-active-delete-");
        try
        {
            var settingsPath = Path.Combine(directory.FullName, "ui-settings.json");
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, settingsPath);
            var personal = service.CreateProfile(ThemeProfileStore.BlueId, "Personal");
            await service.SaveProfileAndApplyAsync(personal);
            Assert.Equal(personal.Id, service.CurrentThemeId);

            await service.DeleteProfileAsync(personal.Id);

            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
            Assert.DoesNotContain(service.ThemeProfiles, entry => entry.Profile.Id == personal.Id);
            using var settings = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
            Assert.Equal(ThemeProfileStore.ClassicId,
                settings.RootElement.GetProperty("ActiveThemeId").GetString());
        }
        finally { directory.Delete(recursive: true); }
    });

    [Fact]
    public Task SavingAPreviewPublishesResourcesOnTheirDispatcherAfterPersistence() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("theme-preview-save-");
        try
        {
            var settingsPath = Path.Combine(directory.FullName, "ui-settings.json");
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, settingsPath);
            var draft = service.CreateProfile(ThemeProfileStore.ClassicId, "Preview");
            draft.CoreColors["MenuBarBrush"] = "#123456";
            service.PreviewProfile(draft);
            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
            Assert.False(File.Exists(settingsPath));
            Assert.DoesNotContain(service.ThemeProfiles, entry => entry.Profile.Id == draft.Id);

            var dispatcher = Dispatcher.CurrentDispatcher;
            var notifications = 0;
            service.ThemeChanged += (_, _) =>
            {
                Assert.True(dispatcher.CheckAccess());
                Assert.True(File.Exists(settingsPath));
                Assert.Equal(draft.Id, service.CurrentThemeId);
                notifications++;
            };
            await Task.Run(() => service.SaveProfileAndApplyAsync(draft));
            service.CancelPreview();

            Assert.Equal(1, notifications);
            Assert.Equal(draft.Id, service.CurrentThemeId);
            Assert.Equal("#123456", service.RequireProfile(draft.Id).Profile.CoreColors["MenuBarBrush"]);
            Assert.Equal(Color.Parse("#123456"), Assert.IsType<SolidColorBrush>(app.Resources["MenuBarBrush"]).Color);
        }
        finally { directory.Delete(recursive: true); }
    });

    [Fact]
    public Task SettingsWriteFailureRollsBackNewProfileAndLeavesTheThemeUnchanged() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("theme-write-failure-");
        try
        {
            var settingsPath = Path.Combine(directory.FullName, "ui-settings.json");
            Directory.CreateDirectory(settingsPath);
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, settingsPath);
            var personal = service.CreateProfile(ThemeProfileStore.ClassicId, "Personal");
            var original = Assert.IsAssignableFrom<ISolidColorBrush>(app.Resources["MenuBarBrush"]).Color;
            personal.CoreColors["MenuBarBrush"] = "#123456";
            service.PreviewProfile(personal);

            await Assert.ThrowsAsync<ThemeStorageException>(() => service.SaveProfileAndApplyAsync(personal));

            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
            Assert.DoesNotContain(service.ThemeProfiles, entry => entry.Profile.Id == personal.Id);
            Assert.False(File.Exists(Path.Combine(directory.FullName, "Themes", $"{personal.Id}.json")));
            Assert.Equal(Color.Parse("#123456"), Assert.IsType<SolidColorBrush>(app.Resources["MenuBarBrush"]).Color);
            service.CancelPreview();
            Assert.Equal(original, Assert.IsType<SolidColorBrush>(app.Resources["MenuBarBrush"]).Color);
        }
        finally { directory.Delete(recursive: true); }
    });

    [Fact]
    public Task ResourceValidationFailureLeavesProfileAndSettingsUnwritten() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("theme-resource-failure-");
        try
        {
            var settingsPath = Path.Combine(directory.FullName, "ui-settings.json");
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, settingsPath);
            var original = app.Resources["MenuBarBrush"];
            app.Resources["TransparentBrush"] = "Invalid brush";
            var profile = service.CreateProfile(ThemeProfileStore.BlueId, "Unusable resources");

            await Assert.ThrowsAsync<ThemeContractException>(() => service.SaveProfileAndApplyAsync(profile));

            Assert.Same(original, app.Resources["MenuBarBrush"]);
            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
            Assert.DoesNotContain(service.ThemeProfiles, entry => entry.Profile.Id == profile.Id);
            Assert.Empty(directory.GetFiles("*", SearchOption.AllDirectories));
        }
        finally { directory.Delete(recursive: true); }
    });

    [Fact]
    public Task DamagedActiveThemeRequiresExplicitRecoveryAndPreservesItsFile() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("theme-recovery-");
        try
        {
            var settingsPath = Path.Combine(directory.FullName, "ui-settings.json");
            var themeDir = Path.Combine(directory.FullName, "Themes");
            Directory.CreateDirectory(themeDir);
            var damagedPath = Path.Combine(themeDir, "damaged.json");
            await File.WriteAllTextAsync(damagedPath, "{ broken JSON");
            await File.WriteAllTextAsync(settingsPath,
                """{"SchemaVersion":4,"ActiveThemeId":"damaged","UiFontFamily":"Inter","UiCornerRadius":4}""");
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, settingsPath);

            var error = await Assert.ThrowsAsync<ThemeRecoveryRequiredException>(() => service.ApplyStoredThemeAsync());
            Assert.Equal("damaged", error.ThemeId);
            Assert.Equal("{ broken JSON", await File.ReadAllTextAsync(damagedPath));
            await service.RecoverToClassicAsync();
            Assert.Equal("{ broken JSON", await File.ReadAllTextAsync(damagedPath));
            await service.ApplyStoredThemeAsync();
            Assert.Equal(ThemeProfileStore.ClassicId, service.CurrentThemeId);
        }
        finally { directory.Delete(recursive: true); }
    });

    [Fact]
    public Task LegacyCustomizedMigratesColorsAndNonColorSettingsToSeparateProfile() => AvaloniaApplicationTestGroup.RunOnDispatcherAsync(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("theme-migration-");
        try
        {
            var settingsPath = Path.Combine(directory.FullName, "ui-settings.json");
            await File.WriteAllTextAsync(settingsPath,
                """{"SchemaVersion":3,"Theme":"Customized","CustomizedColors":{"WindowBackgroundBrush":"#123456"},"CustomizedFontFamily":"Arial","CustomizedCornerRadius":5,"PluginColors":{"absent.plugin":{"surface":{"slot":"#ABCDEF"}}}}""");
            var app = new tndrft.Avalonia.App();
            app.Initialize();
            var service = new UiThemeService(app.Resources, settingsPath);
            await service.ApplyStoredThemeAsync();

            Assert.Equal("custom", service.CurrentThemeId);
            var profile = service.RequireProfile("custom").Profile;
            Assert.Equal("#123456", profile.CoreColors["WindowBackgroundBrush"]);
            Assert.Equal("#ABCDEF", profile.PluginColors["absent.plugin"]["surface"]["slot"]);
            using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
            Assert.Equal(4, saved.RootElement.GetProperty("SchemaVersion").GetInt32());
            Assert.Equal("Arial", saved.RootElement.GetProperty("UiFontFamily").GetString());
            Assert.Equal(5, saved.RootElement.GetProperty("UiCornerRadius").GetDouble());
        }
        finally { directory.Delete(recursive: true); }
    });

}
