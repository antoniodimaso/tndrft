using MERD.Extensibility.Contracts;
using MERD.Extensibility.Loading;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class PluginCatalogCoverageTests
{
    [Fact]
    public async Task CatalogOrdersEntriesAndPersistsNativeConfiguration()
    {
        var store = new RecordingSettingsStore();
        var settings = new MerdPluginSettings();
        using var catalog = new MerdPluginCatalog(
            [Entry("test.zulu", "Zulu"), Entry("test.alpha", "alpha")], settings, store);

        Assert.Equal(["test.alpha", "test.zulu"], catalog.Entries.Select(item => item.Metadata.Id));
        await catalog.SetEnabledAsync("test.zulu", false);

        Assert.False(settings.Enabled["test.zulu"]);
        Assert.False(catalog.Entries.Single(item => item.Metadata.Id == "test.zulu").ConfiguredEnabled);
        Assert.Equal(1, store.SaveCount);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => catalog.SetEnabledAsync("test.missing", true));
    }

    [Fact]
    public async Task CatalogPersistsAndNormalizesLoadOrder()
    {
        var store = new RecordingSettingsStore();
        var settings = new MerdPluginSettings
        {
            LoadOrder = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["test.zulu"] = 1
            }
        };
        using var catalog = new MerdPluginCatalog(
            [Entry("test.zulu", "Zulu"), Entry("test.alpha", "alpha")], settings, store);

        Assert.Equal(["test.zulu", "test.alpha"], catalog.Entries.Select(item => item.Metadata.Id));
        Assert.Equal([1, 2], catalog.Entries.Select(item => item.LoadOrder));

        await catalog.SetLoadOrderAsync(["test.alpha", "test.zulu"]);

        Assert.Equal(1, store.SaveCount);
        Assert.Equal(1, settings.LoadOrder["test.alpha"]);
        Assert.Equal(2, settings.LoadOrder["test.zulu"]);
        Assert.Equal(["test.alpha", "test.zulu"], catalog.Entries.Select(item => item.Metadata.Id));
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.SetLoadOrderAsync(["test.alpha", "test.alpha"]));
    }

    [Fact]
    public async Task ExternalConfigurationMaintainsTrustAndRollsBackExistingValuesOnFailure()
    {
        var package = CreatePackage();
        try
        {
            var settings = new MerdPluginSettings();
            var store = new RecordingSettingsStore();
            using (var catalog = new MerdPluginCatalog(
                       [Entry("test.external", "External", MerdPluginOrigin.External, package)], settings, store))
            {
                await catalog.SetEnabledAsync("test.external", true);
                Assert.True(settings.Enabled["test.external"]);
                Assert.NotEmpty(settings.TrustedPackageHashes["test.external"]);

                await catalog.SetEnabledAsync("test.external", false);
                Assert.False(settings.Enabled["test.external"]);
                Assert.False(settings.TrustedPackageHashes.ContainsKey("test.external"));
            }

            settings.Enabled["test.external"] = true;
            settings.TrustedPackageHashes["test.external"] = "previous-hash";
            using var failingCatalog = new MerdPluginCatalog(
                [Entry("test.external", "External", MerdPluginOrigin.External, package)],
                settings,
                new RecordingSettingsStore(fail: true));

            await Assert.ThrowsAsync<IOException>(() => failingCatalog.SetEnabledAsync("test.external", false));
            Assert.True(settings.Enabled["test.external"]);
            Assert.Equal("previous-hash", settings.TrustedPackageHashes["test.external"]);
        }
        finally
        {
            Directory.Delete(package, recursive: true);
        }
    }

    [Fact]
    public async Task FailedFirstWriteRemovesTentativeValuesAndDisposeIsIdempotent()
    {
        var settings = new MerdPluginSettings();
        var store = new RecordingSettingsStore(fail: true);
        var catalog = new MerdPluginCatalog([Entry("test.native", "Native")], settings, store);

        await Assert.ThrowsAsync<IOException>(() => catalog.SetEnabledAsync("test.native", true));
        Assert.False(settings.Enabled.ContainsKey("test.native"));
        Assert.False(settings.TrustedPackageHashes.ContainsKey("test.native"));

        catalog.Dispose();
        catalog.Dispose();
        Assert.True(store.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => catalog.SetEnabledAsync("test.native", true));
    }

    private static MerdPluginCatalogEntry Entry(
        string id,
        string name,
        MerdPluginOrigin origin = MerdPluginOrigin.Native,
        string packagePath = "native") =>
        new(new MerdPluginMetadata(id, name, "MERD", new Version(1, 0)), origin,
            MerdPluginState.Active, true, true, [], packagePath);

    private static string CreatePackage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"merd-plugin-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "plugin.bin"), "trusted package");
        return path;
    }

    private sealed class RecordingSettingsStore(bool fail = false) : IMerdPluginSettingsStore, IDisposable
    {
        public int SaveCount { get; private set; }
        public bool Disposed { get; private set; }

        public Task<MerdPluginSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new MerdPluginSettings());

        public Task SaveAsync(MerdPluginSettings settings, CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return fail
                ? Task.FromException(new IOException("settings write failed"))
                : Task.CompletedTask;
        }

        public void Dispose() => Disposed = true;
    }
}
