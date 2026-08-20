using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Loading;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class PluginCacheCoverageTests
{
    [Fact]
    public void VerifiedCacheCopiesReusesAndCleansPackageGenerations()
    {
        var root = CreateRoot();
        try
        {
            var source = Path.Combine(root, "source");
            var cacheRoot = Path.Combine(root, "cache");
            Directory.CreateDirectory(Path.Combine(source, "bundle"));
            File.WriteAllText(Path.Combine(source, "plugin.json"), "{}");
            File.WriteAllText(Path.Combine(source, "bundle", "plugin.dll"), "assembly");
            var hash = ExternalPluginTrust.ComputeHash(source);
            var settings = new MerdPluginSettings
            {
                TrustedPackageHashes = new Dictionary<string, string> { ["test.plugin"] = hash }
            };
            Assert.True(ExternalPluginTrust.Matches(settings, "test.plugin", source));
            Assert.False(ExternalPluginTrust.Matches(settings, "other.plugin", source));
            var errors = new List<Exception>();
            var cache = new MerdVerifiedPluginCache(cacheRoot, new CacheClock(), (error, _) => errors.Add(error));

            var first = cache.Prepare(source, "test.plugin", hash, CancellationToken.None);
            Assert.True(File.Exists(Path.Combine(first, "bundle", "plugin.dll")));
            var pluginCache = Path.GetDirectoryName(first)!;
            var retained = Path.Combine(pluginCache, new string('B', 64));
            var stale = Path.Combine(pluginCache, new string('C', 64));
            var temporary = Path.Combine(pluginCache, $".{new string('D', 64)}.old.tmp");
            Directory.CreateDirectory(retained);
            Directory.CreateDirectory(stale);
            Directory.CreateDirectory(temporary);
            Directory.SetLastWriteTimeUtc(retained, DateTime.UtcNow.AddMinutes(-1));
            Directory.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddMinutes(-2));
            Directory.SetLastWriteTimeUtc(temporary, DateTime.UtcNow.AddDays(-2));

            var reused = cache.Prepare(source, "test.plugin", hash.ToLowerInvariant(), CancellationToken.None);
            Assert.Equal(first, reused, ignoreCase: OperatingSystem.IsWindows());
            Assert.True(Directory.Exists(retained));
            Assert.False(Directory.Exists(stale));
            Assert.False(Directory.Exists(temporary));
            Assert.Empty(errors);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void VerifiedCacheRejectsInvalidIdentityFingerprintAndChangedPackage()
    {
        var root = CreateRoot();
        try
        {
            var source = Path.Combine(root, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "file"), "value");
            var cache = new MerdVerifiedPluginCache(Path.Combine(root, "cache"), new CacheClock(), null);
            Assert.Throws<InvalidDataException>(() => cache.Prepare(source, "test.plugin", "bad", CancellationToken.None));
            Assert.Throws<InvalidDataException>(() => cache.Prepare(source, "bad id!", new string('a', 64), CancellationToken.None));
            Assert.Throws<InvalidDataException>(() => cache.Prepare(
                source, "test.plugin", new string('a', 64), CancellationToken.None));
            Assert.Throws<DirectoryNotFoundException>(() => ExternalPluginTrust.ComputeHash(Path.Combine(root, "missing")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"merd-plugin-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private sealed class CacheClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
