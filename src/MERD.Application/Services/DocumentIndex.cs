using MERD.Domain;
using MERD.Domain.Documents;

namespace MERD.Application.Services;

/// <summary>
/// Read-only lookup tables for the current document revision. The index is rebuilt
/// after a structural revision, so callers never mutate index state independently.
/// </summary>
public sealed class DocumentIndex
{
    private readonly IReadOnlyDictionary<Guid, DocumentNode> _nodes;
    private readonly IReadOnlyDictionary<Guid, Guid?> _parents;
    private readonly IReadOnlyDictionary<Guid, Guid> _pages;

    private DocumentIndex(
        IReadOnlyDictionary<Guid, DocumentNode> nodes,
        IReadOnlyDictionary<Guid, Guid?> parents,
        IReadOnlyDictionary<Guid, Guid> pages)
    {
        _nodes = nodes;
        _parents = parents;
        _pages = pages;
    }

    public IReadOnlyDictionary<Guid, DocumentNode> Nodes => _nodes;
    public IReadOnlyDictionary<Guid, Guid?> Parents => _parents;
    public IReadOnlyDictionary<Guid, Guid> Pages => _pages;

    public bool TryGetNode(Guid id, out DocumentNode? node)
        => _nodes.TryGetValue(id, out node);

    public bool TryGetParent(Guid id, out Guid? parentId)
        => _parents.TryGetValue(id, out parentId);

    public bool TryGetPage(Guid id, out Guid pageId)
        => _pages.TryGetValue(id, out pageId);

    public static DocumentIndex Build(MerdProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var nodes = new Dictionary<Guid, DocumentNode>();
        var parents = new Dictionary<Guid, Guid?>();
        var pages = new Dictionary<Guid, Guid>();
        var stack = new Stack<(DocumentNode Node, Guid? Parent, Guid? Page)>();
        foreach (var node in project.Document.Nodes.AsEnumerable().Reverse())
            stack.Push((node, null, node.IsPage ? node.Id : null));

        while (stack.TryPop(out var item))
        {
            nodes[item.Node.Id] = item.Node;
            parents[item.Node.Id] = item.Parent;
            if (item.Page is { } pageId) pages[item.Node.Id] = pageId;
            foreach (var child in item.Node.Children.AsEnumerable().Reverse())
                stack.Push((child, item.Node.Id, item.Page ?? (child.IsPage ? child.Id : null)));
        }

        return new DocumentIndex(nodes, parents, pages);
    }
}
