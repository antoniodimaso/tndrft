using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Documents;

namespace MERD.Application.Results;


public sealed class DocumentSnapshot
{
    private readonly DocumentProject _project;
    private DocumentSnapshot(DocumentProject project, long revision) { _project = project; Revision = revision; }
    public long Revision { get; }
    public Guid DocumentId => _project.Document.Id;
    public string Title => _project.Document.Title;
    public DateTimeOffset ModifiedUtc => _project.Document.ModifiedUtc;
    public ProjectDocument Document => _project.Document;
    public IReadOnlyDictionary<Guid, ProjectAsset> Assets => _project.Assets;
    public DocumentNode? FindNode(Guid nodeId) => _project.Document.FindNode(nodeId);
    public DocumentNode? FindFirstPage() => _project.Document.FindFirstPage();
    public ProjectAsset? FindAsset(Guid assetId) => _project.FindAsset(assetId);
    public static DocumentSnapshot Create(DocumentProject source, long revision = 0)
        => new(source ?? throw new ArgumentNullException(nameof(source)), revision);
    internal DocumentProject MaterializeForPersistence() => _project;
}
