using System.Security.Cryptography;

namespace tndrft.Kernel;

public readonly record struct ContentHash
{
    private const int Sha256HexLength = 64;
    public ContentHash(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length != Sha256HexLength || value.Any(character => !Uri.IsHexDigit(character)))
            throw new ArgumentException("A content hash must be a SHA-256 hexadecimal value.", nameof(value));
        Value = value.ToUpperInvariant();
    }
    public string Value { get; }
    public override string ToString() => Value;
    public static ContentHash FromBytes(ReadOnlySpan<byte> content)
        => new(Convert.ToHexString(SHA256.HashData(content)));
}

public sealed record AssetDescriptor(Guid Id, string FileName, string MediaType, long Length, ContentHash Hash);

public interface IAssetContent
{
    long Length { get; }
    ContentHash Hash { get; }
    ReadOnlyMemory<byte>? TryGetMemory();
    ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default);
}

public sealed class MemoryAssetContent : IAssetContent
{
    private readonly byte[] _bytes;

    public MemoryAssetContent(ReadOnlySpan<byte> bytes)
    {
        _bytes = bytes.ToArray();
        Hash = ContentHash.FromBytes(_bytes);
    }

    public long Length => _bytes.LongLength;
    public ContentHash Hash { get; }
    public ReadOnlyMemory<byte>? TryGetMemory() => _bytes;
    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<Stream>(new MemoryStream(_bytes, writable: false));
    }
}
