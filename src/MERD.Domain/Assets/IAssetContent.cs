namespace MERD.Domain.Assets;

/// <summary>
/// Asset content can be consumed as a stream without forcing callers to make
/// another full byte-array copy. Implementations may expose an in-memory view
/// when one already exists.
/// </summary>
public interface IAssetContent
{
    long Length { get; }
    string Sha256 { get; }
    ReadOnlyMemory<byte>? TryGetMemory();
    ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default);
}
