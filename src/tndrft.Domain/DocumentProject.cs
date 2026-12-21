using System.Collections.Immutable;
using tndrft.Domain.Assets;
using tndrft.Domain.Documents;

namespace tndrft.Domain;

public sealed record DocumentProject
{
    internal DocumentProject() { }

    public ProjectDocument Document { get; internal init; } = ProjectDocument.CreateNew();
    public ImmutableDictionary<Guid, ProjectAsset> Assets { get; internal init; } = ImmutableDictionary<Guid, ProjectAsset>.Empty;

    public static DocumentProject CreateNew(string title = "Untitled document") => new()
    {
        Document = ProjectDocument.CreateNew(title)
    };

    public static DocumentProject Rehydrate(
        ProjectDocument document,
        IEnumerable<ProjectAsset>? assets = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var assetMap = (assets ?? []).ToImmutableDictionary(asset => asset.Id);
        var project = new DocumentProject { Document = document, Assets = assetMap };
        var validation = Validation.DomainRules.Validate(project);
        if (validation.Count != 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, validation));
        return project;
    }

    public DocumentProject WithDocument(ProjectDocument document)
        => this with { Document = document ?? throw new ArgumentNullException(nameof(document)) };

    public DocumentProject WithAssets(ImmutableDictionary<Guid, ProjectAsset> assets)
        => this with { Assets = assets ?? throw new ArgumentNullException(nameof(assets)) };

    public DocumentProject AddAsset(ProjectAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return WithAssets(Assets.Add(asset.Id, asset));
    }

    public DocumentProject RemoveAsset(Guid assetId) => WithAssets(Assets.Remove(assetId));
    public DocumentProject RemoveAssets(IEnumerable<Guid> assetIds) => WithAssets(Assets.RemoveRange(assetIds));

    public ProjectAsset? FindAsset(Guid id) => Assets.GetValueOrDefault(id);
}
