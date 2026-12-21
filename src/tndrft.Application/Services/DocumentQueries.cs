using tndrft.Application.Results;
using tndrft.Domain.Documents;

namespace tndrft.Application.Services;

internal sealed class DocumentQueries(DocumentStore store)
{
    public DocumentSnapshot Snapshot => store.Snapshot;
    public DocumentIndex Index => store.Index;
    public DocumentNode? FindNode(Guid nodeId)
        => store.Index.TryGetNode(nodeId, out var node) ? node : null;

    public Guid? FindFirstPageId() => store.Index.FirstPageId;
}
