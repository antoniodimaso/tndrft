using System.Text.Json;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Contracts;
using tndrft.Infrastructure.Platform;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class InfrastructurePlatformTests
{
    [Fact]
    public async Task PluginSettingsRoundTripNamespacedValuesAndDefensiveCopies()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            using var store = new JsonPluginSettingsStore(paths);
            var empty = await store.LoadAsync();
            empty.Enabled["test.plugin"] = false;
            Assert.Empty((await store.LoadAsync()).Enabled);

            await store.SaveAsync(new PluginSettings
            {
                Version = 3,
                Enabled = new Dictionary<string, bool> { ["test.plugin"] = true },
                TrustedPackageHashes = new Dictionary<string, string>
                {
                    ["test.plugin"] = new string('a', 64)
                },
                Values = new Dictionary<string, Dictionary<string, string?>>
                {
                    ["test.plugin"] = new() { ["persisted"] = "yes" }
                }
            });
            await store.SetValueAsync("test.plugin", "theme", "dark");
            Assert.Equal("dark", await store.GetValueAsync("test.plugin", "theme"));
            Assert.Null(await store.GetValueAsync("test.plugin", "missing"));
            await store.SetValueAsync("test.plugin", "theme", null);
            Assert.Null(await store.GetValueAsync("test.plugin", "theme"));

            using var reopened = new JsonPluginSettingsStore(paths);
            var loaded = await reopened.LoadAsync();
            Assert.True(loaded.Enabled["test.plugin"]);
            Assert.Equal(3, loaded.Version);
            Assert.Equal("yes", loaded.Values["test.plugin"]["persisted"]);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task PluginSettingsRejectMalformedAndOversizedInput()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            foreach (var json in new[]
                     {
                         "null",
                         "{\"version\":0}",
                         "{\"version\":2,\"enabled\":{\"bad id!\":true}}",
                         "{\"version\":2,\"trustedPackageHashes\":{\"test.plugin\":\"bad\"}}",
                         "{\"version\":2,\"values\":{\"test.plugin\":{\"bad\\nkey\":\"x\"}}}"
                     })
            {
                await File.WriteAllTextAsync(paths.PluginSettingsPath, json);
                using var store = new JsonPluginSettingsStore(paths);
                await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
            }
            await using (var oversized = new FileStream(paths.PluginSettingsPath, FileMode.Create))
                oversized.SetLength(1024L * 1024L + 1);
            using (var store = new JsonPluginSettingsStore(paths))
                await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());

            using var valid = new JsonPluginSettingsStore(new TestPaths(Path.Combine(root, "valid")));
            await Assert.ThrowsAsync<ArgumentException>(() => valid.GetValueAsync("bad id!", "key"));
            await Assert.ThrowsAsync<ArgumentException>(() => valid.SetValueAsync("test.plugin", "", "value"));
            valid.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => valid.LoadAsync());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task PluginSettingsVersionTwoIsMigratedAtomicallyWithoutLoadOrder()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            Directory.CreateDirectory(root);
            await File.WriteAllTextAsync(paths.PluginSettingsPath,
                "{\"version\":2,\"enabled\":{\"test.plugin\":true},\"trustedPackageHashes\":{\"test.plugin\":\""
                + new string('a', 64)
                + "\"},\"values\":{\"test.plugin\":{\"key\":\"value\"}},\"loadOrder\":{\"test.plugin\":1}}");

            using var store = new JsonPluginSettingsStore(paths);
            var migrated = await store.LoadAsync();

            Assert.Equal(3, migrated.Version);
            Assert.True(migrated.Enabled["test.plugin"]);
            Assert.Equal("value", migrated.Values["test.plugin"]["key"]);
            var persisted = await File.ReadAllTextAsync(paths.PluginSettingsPath);
            Assert.Contains("\"version\": 3", persisted, StringComparison.Ordinal);
            Assert.DoesNotContain("loadOrder", persisted, StringComparison.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("image.png", "image/png")]
    [InlineData("image.JPG", "image/jpeg")]
    [InlineData("image.gif", "image/gif")]
    [InlineData("image.bmp", "image/bmp")]
    [InlineData("image.webp", "image/webp")]
    [InlineData("image.svg", "image/svg+xml")]
    [InlineData("document.pdf", "application/pdf")]
    [InlineData("data.bin", "application/octet-stream")]
    public async Task AssetReaderDetectsMediaType(string fileName, string mediaType)
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, fileName);
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
            var result = await new LocalAssetFileReader().ReadAsync(path);
            Assert.Equal(mediaType, result.MediaType);
            Assert.Equal([1, 2, 3], result.Data);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task AssetReaderRejectsInvalidMissingAndOversizedFiles()
    {
        var reader = new LocalAssetFileReader();
        await Assert.ThrowsAsync<ArgumentException>(() => reader.ReadAsync(string.Empty));
        await Assert.ThrowsAsync<FileNotFoundException>(() => reader.ReadAsync(
            Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.bin")));

        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "oversized.bin");
            await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                stream.SetLength(100L * 1024L * 1024L + 1);
            await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(path));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ClockAndApplicationPathsExposeStablePlatformLocations()
    {
        var before = DateTimeOffset.UtcNow;
        var now = new SystemClock().UtcNow;
        var after = DateTimeOffset.UtcNow;
        Assert.InRange(now, before, after);

        var paths = new AppPaths("tndrft");
        Assert.EndsWith(Path.Combine("tndrft", "Logs"), paths.LogsDirectory);
        Assert.EndsWith(Path.Combine("tndrft", "Cache"), paths.CacheDirectory);
        Assert.EndsWith(Path.Combine("tndrft", "Plugins"), paths.PluginsDirectory);
        Assert.EndsWith(Path.Combine("tndrft", "plugin-settings.json"), paths.PluginSettingsPath);
        Assert.EndsWith(Path.Combine("tndrft", "ui-settings.json"), paths.UiSettingsPath);
        Assert.EndsWith(Path.Combine("tndrft", "workspace-layout.json"), paths.WorkspaceLayoutPath);
        Assert.EndsWith(Path.Combine("tndrft", "workspace-page-tabs.json"), paths.WorkspacePageTabsPath);
        Assert.EndsWith(Path.Combine("tndrft", "Recovery"), paths.RecoveryDirectory);
        Assert.Throws<ArgumentException>(() => new AppPaths("invalid/name"));

        var renamed = new ProductIdentity("Renamed", "Documents", "Core", "tndrft");
        Assert.Equal(paths.ApplicationDataDirectory, new AppPaths(renamed.StorageNamespace).ApplicationDataDirectory);
    }

    private static string CreateRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tndrft-platform-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class TestPaths(string root) : IAppPaths
    {
        public string ApplicationDataDirectory => root;
        public string LogsDirectory => Path.Combine(root, "logs");
        public string CacheDirectory => Path.Combine(root, "cache");
        public string PluginsDirectory => Path.Combine(root, "plugins");
        public string PluginSettingsPath
        {
            get
            {
                Directory.CreateDirectory(root);
                return Path.Combine(root, "plugin-settings.json");
            }
        }
        public string RecoveryDirectory => Path.Combine(root, "recovery");
    }
}
