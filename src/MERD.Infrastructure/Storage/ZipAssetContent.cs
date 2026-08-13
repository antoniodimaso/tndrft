namespace MERD.Infrastructure.Storage;

/// <summary>Reopens one bounded content-addressed blob on demand.</summary>
internal sealed class ZipAssetContent(
    string packagePath,
    ZipRevisionIndex revisionIndex,
    string entryName,
    long length,
    ContentHash hash,
    IZipRevisionStore store) : IAssetContent
{
    public long Length { get; } = length;
    public ContentHash Hash { get; } = hash;
    public ReadOnlyMemory<byte>? TryGetMemory() => null;

    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
        => store.OpenEntryAsync(packagePath, revisionIndex, entryName, Length, cancellationToken);
}
