using MERD.Application.Results;
using MERD.Domain.Documents;

namespace MERD.Application.Services;

internal sealed class DocumentQueries(DocumentStore store)
{
    public DocumentSnapshot Snapshot => store.Snapshot;
    public DocumentIndex Index => store.Index;
    public DocumentNode? FindNode(Guid nodeId) => store.Project.Document.FindNode(nodeId);
    public Guid? FindFirstPageId() => store.Project.Document.FindFirstPage()?.Id;
}
