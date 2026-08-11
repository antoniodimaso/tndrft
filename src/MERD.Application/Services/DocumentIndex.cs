using System.Collections.ObjectModel;
using System.Collections.Frozen;
using MERD.Domain;
using MERD.Domain.Documents;
using MERD.Application.Results;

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
    private readonly IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> _assetReferences;

    private DocumentIndex(
        IReadOnlyDictionary<Guid, DocumentNode> nodes,
        IReadOnlyDictionary<Guid, Guid?> parents,
        IReadOnlyDictionary<Guid, Guid> pages,
        IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> assetReferences)
    {
        _nodes = new ReadOnlyDictionary<Guid, DocumentNode>(new Dictionary<Guid, DocumentNode>(nodes));
        _parents = new ReadOnlyDictionary<Guid, Guid?>(new Dictionary<Guid, Guid?>(parents));
        _pages = new ReadOnlyDictionary<Guid, Guid>(new Dictionary<Guid, Guid>(pages));
        _assetReferences = new ReadOnlyDictionary<Guid, IReadOnlySet<Guid>>(
            new Dictionary<Guid, IReadOnlySet<Guid>>(assetReferences));
    }

    public IReadOnlyDictionary<Guid, DocumentNode> Nodes => _nodes;
    public IReadOnlyDictionary<Guid, Guid?> Parents => _parents;
    public IReadOnlyDictionary<Guid, Guid> Pages => _pages;
    public IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> AssetReferences => _assetReferences;

    public bool TryGetNode(Guid id, out DocumentNode? node)
        => _nodes.TryGetValue(id, out node);

    public bool TryGetParent(Guid id, out Guid? parentId)
        => _parents.TryGetValue(id, out parentId);

    public bool TryGetPage(Guid id, out Guid pageId)
        => _pages.TryGetValue(id, out pageId);

    public bool TryGetAssetReferences(Guid pageNodeId, out IReadOnlySet<Guid>? assetIds)
        => _assetReferences.TryGetValue(pageNodeId, out assetIds);

    public static DocumentIndex Build(MerdProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var nodes = new Dictionary<Guid, DocumentNode>();
        var parents = new Dictionary<Guid, Guid?>();
        var pages = new Dictionary<Guid, Guid>();
        var assetReferences = new Dictionary<Guid, IReadOnlySet<Guid>>();
        var stack = new Stack<(DocumentNode Node, Guid? Parent, Guid? Page)>();
        foreach (var node in project.Document.Nodes.AsEnumerable().Reverse())
            stack.Push((node, null, node.IsPage ? node.Id : null));

        while (stack.TryPop(out var item))
        {
            nodes[item.Node.Id] = item.Node;
            parents[item.Node.Id] = item.Parent;
            if (item.Page is { } pageId) pages[item.Node.Id] = pageId;
            if (item.Node.Page is { } page)
            {
                assetReferences[item.Node.Id] = DocumentAssetReferences.Collect(page).ToFrozenSet();
            }
            foreach (var child in item.Node.Children.AsEnumerable().Reverse())
                stack.Push((child, item.Node.Id, item.Page ?? (child.IsPage ? child.Id : null)));
        }

        return new DocumentIndex(nodes, parents, pages, assetReferences);
    }

    /// <summary>
    /// Produces the index for a new revision. While the aggregate is represented
    /// by mutable classes commands are isolated through cloning, therefore node
    /// references must be refreshed. The change set keeps this API stable for the
    /// immutable model, where page-local tables can be structurally shared.
    /// </summary>
    public DocumentIndex Update(MerdProject project, DocumentChangeSet changes)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(changes);
        return Build(project);
    }
}
