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

    public static MerdProject Rehydrate(
        MerdDocument document,
        IEnumerable<ProjectAsset>? assets = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var assetMap = (assets ?? []).ToImmutableDictionary(asset => asset.Id);
        var project = new MerdProject { Document = document, Assets = assetMap };
        var validation = Validation.DomainRules.Validate(project);
        if (validation.Count != 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, validation));
        return project;
    }

    public MerdProject WithDocument(MerdDocument document)
        => this with { Document = document ?? throw new ArgumentNullException(nameof(document)) };

    public MerdProject WithAssets(ImmutableDictionary<Guid, ProjectAsset> assets)
        => this with { Assets = assets ?? throw new ArgumentNullException(nameof(assets)) };

    public MerdProject AddAsset(ProjectAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return WithAssets(Assets.Add(asset.Id, asset));
    }

    public MerdProject RemoveAsset(Guid assetId) => WithAssets(Assets.Remove(assetId));
    public MerdProject RemoveAssets(IEnumerable<Guid> assetIds) => WithAssets(Assets.RemoveRange(assetIds));

    public ProjectAsset? FindAsset(Guid id) => Assets.GetValueOrDefault(id);
}
