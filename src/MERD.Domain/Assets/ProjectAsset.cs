using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace MERD.Domain.Assets;

public sealed class ProjectAsset : IAssetContent
{
    private readonly byte[] _data;

    private ProjectAsset(Guid id, string fileName, string mediaType, byte[] data)
    {
        if (id == Guid.Empty) throw new ArgumentException("The asset identifier cannot be empty.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        ArgumentNullException.ThrowIfNull(data);

        Id = id;
        FileName = fileName;
        MediaType = mediaType;
        _data = data;
        Sha256 = Convert.ToHexString(SHA256.HashData(data));
    }

    public Guid Id { get; }
    public string FileName { get; }
    public string MediaType { get; }
    public string Sha256 { get; }

    [JsonIgnore]
    public ReadOnlyMemory<byte> Data => _data;

    public long Length => _data.LongLength;

    public ReadOnlyMemory<byte>? TryGetMemory() => _data;

    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<Stream>(new MemoryStream(_data, writable: false));
    }

    public static ProjectAsset Create(
        Guid id,
        string fileName,
        string mediaType,
        ReadOnlySpan<byte> data)
        => new(id, fileName, mediaType, data.ToArray());

    public static ProjectAsset Create(
        string fileName,
        string mediaType,
        ReadOnlySpan<byte> data)
        => Create(Guid.NewGuid(), fileName, mediaType, data);

    internal static ProjectAsset FromOwnedBytes(
        Guid id,
        string fileName,
        string mediaType,
        byte[] data)
        => new(id, fileName, mediaType, data);
}
