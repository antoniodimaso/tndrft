using System.Text.Json;
using MERD.Domain;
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

        var documentBytes = JsonSerializer.SerializeToUtf8Bytes(source.Document, Json);
        var document = JsonSerializer.Deserialize<MerdDocument>(documentBytes, Json)
            ?? throw new InvalidDataException("The document could not be prepared for persistence.");
        var snapshot = new MerdProject { Document = document };
        foreach (var (id, asset) in source.Assets)
        {
            snapshot.Assets.Add(id, asset);
        }
        return snapshot;
    }
}
