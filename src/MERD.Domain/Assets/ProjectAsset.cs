using System.Text.Json.Serialization;

namespace MERD.Domain.Assets;

public sealed class ProjectAsset
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string FileName { get; init; } = "asset.bin";
    public string MediaType { get; init; } = "application/octet-stream";
    public string Sha256 { get; init; } = string.Empty;

    [JsonIgnore]
    public byte[] Data { get; init; } = [];
}
