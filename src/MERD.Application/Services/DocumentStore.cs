using MERD.Application.Results;
using MERD.Domain;

namespace MERD.Application.Services;

internal sealed class DocumentStore
{
    private MerdProject _project;
    private DocumentSnapshot? _snapshot;

    public DocumentStore(MerdProject project)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        Index = DocumentIndex.Build(project);
    }

    public long Revision { get; private set; }
    public MerdProject Project => _project;
    public DocumentIndex Index { get; private set; }
    public DocumentSnapshot Snapshot => _snapshot ??= DocumentSnapshot.Create(_project, Revision);

    public void Replace(MerdProject project)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        Revision++;
        Index = DocumentIndex.Build(project, Revision);
        _snapshot = null;
    }

    public (long PreviousRevision, long Revision) Apply(
        MerdProject project,
        DocumentChangeSet changes,
        bool changesStructure,
        DateTimeOffset modifiedUtc)
    {
        var previousRevision = Revision;
        var updated = project with { Document = project.Document with { ModifiedUtc = modifiedUtc } };
        var nextRevision = previousRevision + 1;
        Index = changesStructure
            ? DocumentIndex.Build(updated, nextRevision)
            : Index.Update(updated, changes, nextRevision);
        _project = updated;
        Revision = nextRevision;
        _snapshot = null;
        return (previousRevision, Revision);
    }

    public (long PreviousRevision, long Revision) Touch(DateTimeOffset modifiedUtc)
        => Apply(_project, DocumentChangeSet.Document, changesStructure: false, modifiedUtc);

    public void MarkSaved(DateTimeOffset modifiedUtc, long savedRevision)
    {
        if (Revision != savedRevision) return;
        _project = _project with { Document = _project.Document with { ModifiedUtc = modifiedUtc } };
        _snapshot = null;
    }
}
