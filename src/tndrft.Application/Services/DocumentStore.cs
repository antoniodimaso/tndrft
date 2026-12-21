using tndrft.Application.Results;
using tndrft.Domain;
using tndrft.Domain.Assets;

namespace tndrft.Application.Services;

internal sealed class DocumentStore
{
    private DocumentProject _project;
    private DocumentSnapshot? _snapshot;

    public DocumentStore(DocumentProject project)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        Index = DocumentIndex.Build(project);
    }

    public long Revision { get; private set; }
    public DocumentProject Project => _project;
    public DocumentIndex Index { get; private set; }
    public DocumentSnapshot Snapshot => _snapshot ??= DocumentSnapshot.Create(_project, Revision);

    public void Replace(DocumentProject project)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        Revision++;
        Index = DocumentIndex.Build(project, Revision);
        _snapshot = null;
    }

    public (long PreviousRevision, long Revision) Apply(
        DocumentProject project,
        DocumentChangeSet changes,
        bool changesStructure,
        DateTimeOffset modifiedUtc)
    {
        var previousRevision = Revision;
        var updated = project.WithDocument(project.Document.WithModifiedUtc(modifiedUtc));
        var nextRevision = previousRevision + 1;
        Index = changesStructure
            ? DocumentIndex.Build(updated, nextRevision)
            : Index.Update(updated, changes, nextRevision);
        _project = updated;
        Revision = nextRevision;
        _snapshot = null;
        return (previousRevision, Revision);
    }

    public void MarkSaved(DateTimeOffset modifiedUtc, long savedRevision)
    {
        if (Revision != savedRevision) return;
        _project = _project.WithDocument(_project.Document.WithModifiedUtc(modifiedUtc));
        _snapshot = null;
    }

    public void RebindPersistedAssets(DocumentProject persisted)
    {
        ArgumentNullException.ThrowIfNull(persisted);
        var assets = _project.Assets.ToBuilder();
        foreach (var current in _project.Assets)
        {
            if (persisted.Assets.TryGetValue(current.Key, out var saved)
                && current.Value.Hash == saved.Hash)
            {
                assets[current.Key] = ProjectAsset.FromContent(
                    current.Value.Id, current.Value.FileName, current.Value.MediaType, saved.Content);
            }
        }
        _project = _project.WithAssets(assets.ToImmutable());
        _snapshot = null;
    }

    public void Restore(DocumentProject project, long revision, DocumentIndex index)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(index);
        _project = project;
        Revision = revision;
        Index = index;
        _snapshot = null;
    }
}
