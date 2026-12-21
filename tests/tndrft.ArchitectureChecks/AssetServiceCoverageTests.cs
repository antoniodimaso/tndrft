using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Domain.Assets;
using tndrft.Domain.Validation;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class AssetServiceCoverageTests
{
    [Fact]
    public async Task AssetPreparationDeduplicatesAndRejectsInvalidMetadata()
    {
        var session = new DocumentSession();
        var reader = new MutableReader(new AssetFileContent("asset.bin", "application/octet-stream", [1, 2, 3]));
        var service = new AssetService(session, reader);
        var added = await service.AddFileAsync("asset.bin");
        Assert.Single(session.Snapshot.Assets);
        Assert.Same(added, await service.CommitPreparedAsync(added));
        Assert.Same(added, await service.PrepareFileAsync("same.bin"));
        Assert.Same(added, await service.CommitPreparedAsync(ProjectAsset.Create(
            "copy.bin", "application/octet-stream", [1, 2, 3])));

        reader.Content = new AssetFileContent("../escape.bin", "application/octet-stream", [1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PrepareFileAsync("escape.bin"));
        reader.Content = new AssetFileContent("asset.bin", "", [1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PrepareFileAsync("bad-media.bin"));
        reader.Content = new AssetFileContent(new string('x', 261), "application/octet-stream", [1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PrepareFileAsync("long-name.bin"));
        reader.Content = new AssetFileContent("asset.bin", new string('x', 256), [1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PrepareFileAsync("long-media.bin"));
        reader.Content = new AssetFileContent("asset.bin", "application/octet-stream", null!);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PrepareFileAsync("null.bin"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PrepareFileAsync(""));
    }

    [Fact]
    public async Task AssetCommitRejectsConflictingIdentityAndOversizedContent()
    {
        var session = new DocumentSession();
        var service = new AssetService(session, new MutableReader(
            new AssetFileContent("unused", "application/octet-stream", [])));
        var original = ProjectAsset.Create(Guid.NewGuid(), "one.bin", "application/octet-stream", [1]);
        await service.CommitPreparedAsync(original);
        var conflict = ProjectAsset.Create(original.Id, "two.bin", "application/octet-stream", [2]);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CommitPreparedAsync(conflict));
        var oversized = ProjectAsset.FromContent(
            Guid.NewGuid(), "huge.bin", "application/octet-stream", new OversizedContent());
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CommitPreparedAsync(oversized));
    }

    private sealed class MutableReader(AssetFileContent content) : IAssetFileReader
    {
        public AssetFileContent Content { get; set; } = content;
        public Task<AssetFileContent> ReadAsync(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(Content);
    }

    private sealed class OversizedContent : IAssetContent
    {
        public long Length => DomainRules.MaxAssetBytes + 1;
        public ContentHash Hash => new(new string('a', 64));
        public ReadOnlyMemory<byte>? TryGetMemory() => null;
        public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
