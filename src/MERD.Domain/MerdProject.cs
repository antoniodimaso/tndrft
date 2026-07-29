using MERD.Domain.Assets;
using MERD.Domain.Documents;

namespace MERD.Domain;

public sealed class MerdProject
{
    public MerdDocument Document { get; set; } = MerdDocument.CreateNew();
    public Dictionary<Guid, ProjectAsset> Assets { get; } = [];

    public static MerdProject CreateNew(string title = "Documento senza titolo") => new()
    {
        Document = MerdDocument.CreateNew(title)
    };

    public ProjectAsset? FindAsset(Guid id) => Assets.GetValueOrDefault(id);
}
