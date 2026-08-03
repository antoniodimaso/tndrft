using System.Text.Json;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Documents;

namespace MERD.Application.Services;

public static class ProjectSnapshot
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 128
    };

    public static MerdProject Create(MerdProject source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var document = JsonSerializer.Deserialize<MerdDocument>(
            JsonSerializer.Serialize(source.Document, Json),
            Json) ?? throw new InvalidDataException("The document could not be prepared for persistence.");
        var snapshot = new MerdProject { Document = document };
        foreach (var (id, asset) in source.Assets)
        {
            snapshot.Assets.Add(id, new ProjectAsset
            {
                Id = asset.Id,
                FileName = asset.FileName,
                MediaType = asset.MediaType,
                Sha256 = asset.Sha256,
                Data = asset.Data.ToArray()
            });
        }
        return snapshot;
    }
}
