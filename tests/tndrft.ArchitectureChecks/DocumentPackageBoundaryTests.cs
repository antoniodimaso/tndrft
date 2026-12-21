using System.IO.Compression;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Infrastructure.Storage;
using tndrft.Kernel;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class DocumentPackageBoundaryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForeignFileRenamedToNativeExtensionIsRejectedWithoutReplacingIt(bool archive)
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "unsupported.tndrft");
            if (archive)
            {
                using var package = ZipFile.Open(path, ZipArchiveMode.Create);
                package.CreateEntry("manifest.json");
            }
            else
            {
                await File.WriteAllBytesAsync(path, new byte[128]);
            }

            var before = await File.ReadAllBytesAsync(path);
            var repository = new ProjectPackageRepository();
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(path));
            Assert.Contains("Unsupported document format", error.Message);
            await Assert.ThrowsAsync<InvalidDataException>(
                () => repository.SaveAsync(path, DocumentProject.CreateNew("New document")));
            Assert.Equal(before, await File.ReadAllBytesAsync(path));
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
            var source = Path.Combine(root, "source.tndrft");
            var destination = Path.Combine(root, "destination.tndrft");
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
            var path = Path.Combine(root, "atomic.tndrft");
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
            var path = Path.Combine(root, "cancelled.tndrft");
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
        var root = Path.Combine(Path.GetTempPath(), $"tndrft-package-boundary-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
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
