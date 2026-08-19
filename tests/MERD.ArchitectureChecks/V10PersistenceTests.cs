using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Infrastructure.Storage;
using MERD.Kernel;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class V10PersistenceTests
{
    [Fact]
    public async Task SaveCreatesOneCanonicalV10Zip()
    {
        var root = Path.Combine(Path.GetTempPath(), $"merd-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "document.merd");

        try
        {
            await new MerdPackageRepository().SaveAsync(path, MerdProject.CreateNew("v10"));

            using var archive = ZipFile.OpenRead(path);
            Assert.Equal(["document.json", "manifest.json"],
                archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));

            var manifestEntry = archive.GetEntry("manifest.json");
            Assert.NotNull(manifestEntry);
            await using var stream = manifestEntry.Open();
            using var manifest = await JsonDocument.ParseAsync(stream);
            Assert.Equal("merd-document", manifest.RootElement.GetProperty("format").GetString());
            Assert.Equal(10, manifest.RootElement.GetProperty("version").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ReaderRejectsNonV10AndUnsafeZipLayouts()
    {
        var root = CreateRoot();
        try
        {
            var repository = new MerdPackageRepository();
            var canonical = Path.Combine(root, "canonical.merd");
            await repository.SaveAsync(canonical, MerdProject.CreateNew("strict reader"));

            var oldVersion = Path.Combine(root, "v9.merd");
            File.Copy(canonical, oldVersion);
            RewriteManifest(oldVersion, manifest => manifest["version"] = 9);
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(oldVersion));

            foreach (var (name, entryName) in new[]
                     {
                         ("unexpected", "other.json"),
                         ("traversal", "../outside.bin"),
                         ("duplicate", "document.json")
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
    public async Task SaveAsReturnsAssetsBoundToDestination()
    {
        var root = CreateRoot();
        try
        {
            var repository = new MerdPackageRepository();
            var source = Path.Combine(root, "source.merd");
            var destination = Path.Combine(root, "destination.merd");
            var bytes = new byte[] { 4, 8, 15, 16, 23, 42 };
            var asset = ProjectAsset.Create(Guid.NewGuid(), "numbers.bin", "application/octet-stream", bytes);
            var project = MerdProject.CreateNew("save as").AddAsset(asset);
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
            var repository = new MerdPackageRepository();
            var path = Path.Combine(root, "atomic.merd");
            var baseline = MerdProject.CreateNew("baseline");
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
            var repository = new MerdPackageRepository();
            var path = Path.Combine(root, "cancelled.merd");
            var baseline = MerdProject.CreateNew("baseline");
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
