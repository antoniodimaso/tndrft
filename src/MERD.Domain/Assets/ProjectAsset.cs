namespace MERD.Domain.Assets;

public sealed class ProjectAsset
{
    private ProjectAsset(Guid id, string fileName, string mediaType, IAssetContent content)
    {
        if (id == Guid.Empty) throw new ArgumentException("The asset identifier cannot be empty.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length < 0) throw new ArgumentOutOfRangeException(nameof(content));

        Id = id;
        FileName = fileName;
        MediaType = mediaType;
        Content = content;
    }

    public Guid Id { get; }
    public string FileName { get; }
    public string MediaType { get; }
    public IAssetContent Content { get; }
    public string Sha256 => Content.Hash.Value;
    public ContentHash Hash => Content.Hash;
    public long Length => Content.Length;

    public static ProjectAsset Create(
        Guid id,
        string fileName,
        string mediaType,
        ReadOnlySpan<byte> data)
        => new(id, fileName, mediaType, new MemoryAssetContent(data));

    public static ProjectAsset Create(
        string fileName,
        string mediaType,
        ReadOnlySpan<byte> data)
        => Create(Guid.NewGuid(), fileName, mediaType, data);

    internal static ProjectAsset FromContent(
        Guid id,
        string fileName,
        string mediaType,
        IAssetContent content)
        => new(id, fileName, mediaType, content);
}
