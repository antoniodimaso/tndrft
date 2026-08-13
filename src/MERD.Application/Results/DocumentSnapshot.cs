using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Documents;

namespace MERD.Application.Results;

/// <summary>An O(1), immutable view of a document revision.</summary>
public sealed class DocumentSnapshot
{
    private readonly MerdProject _project;
    private DocumentSnapshot(MerdProject project, long revision) { _project = project; Revision = revision; }
    public long Revision { get; }
    public Guid DocumentId => _project.Document.Id;
    public string Title => _project.Document.Title;
    public DateTimeOffset ModifiedUtc => _project.Document.ModifiedUtc;
    public MerdDocument Document => _project.Document;
    public IReadOnlyDictionary<Guid, ProjectAsset> Assets => _project.Assets;
    public DocumentNode? FindNode(Guid nodeId) => _project.Document.FindNode(nodeId);
    public DocumentNode? FindFirstPage() => _project.Document.FindFirstPage();
    public ProjectAsset? FindAsset(Guid assetId) => _project.FindAsset(assetId);
    public static DocumentSnapshot Create(MerdProject source, long revision = 0)
        => new(source ?? throw new ArgumentNullException(nameof(source)), revision);
    internal MerdProject MaterializeForPersistence() => _project;
}
