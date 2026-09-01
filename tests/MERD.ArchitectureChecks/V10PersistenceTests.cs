using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Validation;
using MERD.Infrastructure.Storage;
using MERD.Kernel;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class V10PersistenceTests
{
    [Fact]
    public async Task ApplicationReaderRejectsV10WithMigrationDiagnostic()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "legacy-v10.merd");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                await using (var stream = archive.CreateEntry("manifest.json").Open())
                    await JsonSerializer.SerializeAsync(stream, new { format = "merd-document", version = 10 });
                await using (var database = archive.CreateEntry("project_data.db").Open())
                    await database.WriteAsync(new byte[] { 1 });
            }

            var exception = await Assert.ThrowsAsync<InvalidDataException>(
                () => new ProjectPackageRepository().LoadAsync(path));
            Assert.Contains("external v10-to-v11 migration", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SaveCreatesOneCanonicalV12Container()
    {
        var root = Path.Combine(Path.GetTempPath(), $"merd-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "document.merd");

        try
        {
            await new ProjectPackageRepository().SaveAsync(path, DocumentProject.CreateNew("v10"));

            Assert.True(AppendOnlyProjectContainer.LooksLikeV12(path));
            var loaded = await new ProjectPackageRepository().LoadAsync(path);
            Assert.Equal("v10", loaded.Document.Title);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ReaderRejectsNonV11AndUnsafeZipLayouts()
    {
        var root = CreateRoot();
        try
        {
            var repository = new ProjectPackageRepository();
            var canonical = Path.Combine(root, "canonical.merd");
            await repository.SaveV11CompatibilityAsync(canonical, DocumentProject.CreateNew("strict reader"));

            var oldVersion = Path.Combine(root, "v9.merd");
            File.Copy(canonical, oldVersion);
            RewriteManifest(oldVersion, manifest => manifest["version"] = 9);
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(oldVersion));

            foreach (var (name, update) in new (string, Action<JsonObject>)[]
                     {
                         ("wrong-format", manifest => manifest["format"] = "other"),
                         ("wrong-database-entry", manifest => manifest["database"]!.AsObject()["entry"] = "other.db"),
                         ("invalid-database-hash", manifest => manifest["database"]!.AsObject()["sha256"] = "bad"),
                         ("invalid-plugin", manifest => manifest["plugins"]!.AsArray().Add(new JsonObject
                         {
                             ["pluginId"] = "bad id!", ["typeId"] = "type", ["schemaVersion"] = 1, ["scope"] = "state"
                         }))
                     })
            {
                var invalid = Path.Combine(root, $"{name}.merd");
                File.Copy(canonical, invalid);
                RewriteManifest(invalid, update);
                await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(invalid));
            }

            foreach (var (name, update) in new (string, Action<JsonObject>)[]
                     {
                         ("wrong-database-length", manifest => manifest["database"]!.AsObject()["length"] = 1),
                         ("missing-database-declaration", manifest => manifest["database"] = null),
                         ("empty-asset-id", manifest => manifest["assets"]!.AsArray().Add(Asset(Guid.Empty))),
                         ("invalid-asset-hash", manifest =>
                         {
                             var asset = Asset(Guid.NewGuid());
                             asset["sha256"] = "bad";
                             manifest["assets"]!.AsArray().Add(asset);
                         }),
                         ("wrong-asset-entry", manifest =>
                         {
                             var asset = Asset(Guid.NewGuid());
                             asset["entry"] = "assets/wrong";
                             manifest["assets"]!.AsArray().Add(asset);
                         }),
                         ("invalid-asset-name", manifest =>
                         {
                             var asset = Asset(Guid.NewGuid());
                             asset["fileName"] = "../escape.bin";
                             manifest["assets"]!.AsArray().Add(asset);
                         }),
                         ("invalid-asset-media", manifest =>
                         {
                             var asset = Asset(Guid.NewGuid());
                             asset["mediaType"] = string.Empty;
                             manifest["assets"]!.AsArray().Add(asset);
                         })
                     })
            {
                var invalid = Path.Combine(root, $"{name}.merd");
                File.Copy(canonical, invalid);
                RewriteManifest(invalid, update);
                await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(invalid));
            }

            var normalizedCollections = Path.Combine(root, "normalized-collections.merd");
            File.Copy(canonical, normalizedCollections);
            RewriteManifest(normalizedCollections, manifest =>
            {
                manifest["assets"] = null;
                manifest["plugins"] = null;
            });
            Assert.Equal("strict reader",
                (await repository.LoadAsync(normalizedCollections)).Document.Title);

            var missing = Path.Combine(root, "missing-document.merd");
            File.Copy(canonical, missing);
            DeleteEntry(missing, "project_data.db");
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(missing));

            var corrupted = Path.Combine(root, "corrupted-database.merd");
            File.Copy(canonical, corrupted);
            RewriteManifest(corrupted, manifest =>
                manifest["database"]!.AsObject()["sha256"] = new string('0', 64));
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(corrupted));

            var oversizedAsset = Path.Combine(root, "oversized-asset.merd");
            File.Copy(canonical, oversizedAsset);
            RewriteManifest(oversizedAsset, manifest => manifest["assets"]!.AsArray().Add(new JsonObject
            {
                ["id"] = Guid.NewGuid(),
                ["entry"] = $"assets/sha256/aa/{new string('a', 64)}",
                ["fileName"] = "oversized.bin",
                ["mediaType"] = "application/octet-stream",
                ["sha256"] = new string('a', 64),
                ["length"] = DomainRules.MaxAssetBytes + 1
            }));
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(oversizedAsset));

            foreach (var (name, entryName) in new[]
                     {
                         ("unexpected", "other.json"),
                         ("traversal", "../outside.bin"),
                         ("duplicate", "document.json"),
                         ("ambiguous-case", "Document.json"),
                         ("backslash", "assets\\bad.bin"),
                         ("directory", "folder/")
                     })
            {
                var path = Path.Combine(root, $"{name}.merd");
                File.Copy(canonical, path);
                using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    var entry = archive.CreateEntry(entryName);
                    await using var stream = entry.Open();
                    await stream.WriteAsync(new byte[] { 1 });
                }
                await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(path));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ReaderRejectsAHighlyCompressedExpandedSizeBomb()
    {
        var root = CreateRoot();
        try
        {
            var canonical = Path.Combine(root, "canonical.merd");
            var path = Path.Combine(root, "zip-bomb.merd");
            await new ProjectPackageRepository().SaveV11CompatibilityAsync(canonical, DocumentProject.CreateNew("bomb"));
            using (var source = ZipFile.OpenRead(canonical))
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var sourceEntry in source.Entries)
                {
                    var destinationEntry = archive.CreateEntry(sourceEntry.FullName, CompressionLevel.NoCompression);
                    await using var input = sourceEntry.Open();
                    await using var output = destinationEntry.Open();
                    await input.CopyToAsync(output);
                }

                var entry = archive.CreateEntry("bomb.bin", CompressionLevel.Optimal);
                await using var stream = entry.Open();
                var zeros = new byte[64 * 1024];
                for (var written = 0L; written < 513L * 1024L * 1024L; written += zeros.Length)
                    await stream.WriteAsync(zeros);
            }

            Assert.True(new FileInfo(path).Length < 512L * 1024L * 1024L);
            await Assert.ThrowsAsync<InvalidDataException>(
                () => new ProjectPackageRepository().LoadAsync(path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsReturnsAssetsBoundToDestination()
    {
        var root = CreateRoot();
        try
        {
            var repository = new ProjectPackageRepository();
            var source = Path.Combine(root, "source.merd");
            var destination = Path.Combine(root, "destination.merd");
            var bytes = new byte[] { 4, 8, 15, 16, 23, 42 };
            var asset = ProjectAsset.Create(Guid.NewGuid(), "numbers.bin", "application/octet-stream", bytes);
            var project = DocumentProject.CreateNew("save as").AddAsset(asset);
            var sourceResult = await repository.SaveAsync(source, project);

            var destinationResult = await repository.SaveAsync(destination, sourceResult.Project);
            File.Delete(source);

            var rebound = destinationResult.Project.Assets[asset.Id];
            await using var stream = await rebound.Content.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            Assert.Equal(bytes, memory.ToArray());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task FailedSaveLeavesPreviousFileIntact()
    {
        var root = CreateRoot();
        try
        {
            var repository = new ProjectPackageRepository();
            var path = Path.Combine(root, "atomic.merd");
            var baseline = DocumentProject.CreateNew("baseline");
            await repository.SaveAsync(path, baseline);
            var before = await File.ReadAllBytesAsync(path);

            var declared = new byte[] { 1, 2, 3, 4 };
            var actual = new byte[] { 5, 6, 7, 8 };
            var content = new InconsistentAssetContent(declared, actual);
            var asset = ProjectAsset.FromContent(
                Guid.NewGuid(), "unstable.bin", "application/octet-stream", content);
            await Assert.ThrowsAsync<InvalidDataException>(
                () => repository.SaveAsync(path, baseline.AddAsset(asset)));

            Assert.Equal(before, await File.ReadAllBytesAsync(path));
            var reopened = await repository.LoadAsync(path);
            Assert.Equal(baseline.Document.Id, reopened.Document.Id);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task CancellationDuringSaveLeavesPreviousFileIntact()
    {
        var root = CreateRoot();
        try
        {
            var repository = new ProjectPackageRepository();
            var path = Path.Combine(root, "cancelled.merd");
            var baseline = DocumentProject.CreateNew("baseline");
            await repository.SaveAsync(path, baseline);
            var before = await File.ReadAllBytesAsync(path);

            using var cancellation = new CancellationTokenSource();
            var content = new CancellingAssetContent(new byte[256 * 1024], cancellation);
            var asset = ProjectAsset.FromContent(
                Guid.NewGuid(), "cancel.bin", "application/octet-stream", content);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => repository.SaveAsync(path, baseline.AddAsset(asset), cancellation.Token));

            Assert.Equal(before, await File.ReadAllBytesAsync(path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"merd-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void RewriteManifest(string path, Action<JsonObject> update)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        var original = archive.GetEntry("manifest.json")
            ?? throw new InvalidDataException("Missing manifest fixture.");
        JsonObject manifest;
        using (var stream = original.Open()) manifest = JsonNode.Parse(stream)!.AsObject();
        original.Delete();
        update(manifest);
        var replacement = archive.CreateEntry("manifest.json", CompressionLevel.Fastest);
        using var output = replacement.Open();
        JsonSerializer.Serialize(output, manifest);
    }

    private static void DeleteEntry(string path, string entryName)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        (archive.GetEntry(entryName) ?? throw new InvalidDataException("Missing fixture entry.")).Delete();
    }

    private static JsonObject Asset(Guid id)
    {
        var hash = new string('a', 64);
        return new JsonObject
        {
            ["id"] = id,
            ["entry"] = $"assets/sha256/aa/{hash}",
            ["fileName"] = "asset.bin",
            ["mediaType"] = "application/octet-stream",
            ["sha256"] = hash,
            ["length"] = 1
        };
    }

    private sealed class InconsistentAssetContent(byte[] declared, byte[] actual) : IAssetContent
    {
        public long Length => declared.LongLength;
        public ContentHash Hash { get; } = ContentHash.FromBytes(declared);
        public ReadOnlyMemory<byte>? TryGetMemory() => null;
        public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<Stream>(new MemoryStream(actual, writable: false));
        }
    }

    private sealed class CancellingAssetContent(
        byte[] bytes,
        CancellationTokenSource cancellation) : IAssetContent
    {
        public long Length => bytes.LongLength;
        public ContentHash Hash { get; } = ContentHash.FromBytes(bytes);
        public ReadOnlyMemory<byte>? TryGetMemory() => null;
        public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            cancellation.Cancel();
            return ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }
    }
}
