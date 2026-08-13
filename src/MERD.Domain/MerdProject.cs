using System.Collections.Immutable;
using MERD.Domain.Assets;
using MERD.Domain.Documents;

namespace MERD.Domain;

public sealed record MerdProject
{
    internal MerdProject() { }

    public MerdDocument Document { get; internal init; } = MerdDocument.CreateNew();
    public ImmutableDictionary<Guid, ProjectAsset> Assets { get; internal init; } = ImmutableDictionary<Guid, ProjectAsset>.Empty;

    public static MerdProject CreateNew(string title = "Untitled document") => new()
    {
        Document = MerdDocument.CreateNew(title)
    };

    public ProjectAsset? FindAsset(Guid id) => Assets.GetValueOrDefault(id);
}
