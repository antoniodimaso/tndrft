using System.Collections.Immutable;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Documents;

namespace MERD.Application.Services;

/// <summary>
/// Immutable lookup tables for one document revision. Local immutable changes
/// refresh only the structurally changed paths and share every unaffected table entry.
/// </summary>
public sealed class DocumentIndex
{
    private readonly ImmutableDictionary<Guid, DocumentNode> _nodes;
    private readonly ImmutableDictionary<Guid, Guid?> _parents;
    private readonly ImmutableDictionary<Guid, Guid> _pages;
    private readonly ImmutableDictionary<Guid, ImmutableHashSet<Guid>> _assetReferences;

    private DocumentIndex(
        long revision,
        ImmutableDictionary<Guid, DocumentNode> nodes,
        ImmutableDictionary<Guid, Guid?> parents,
        ImmutableDictionary<Guid, Guid> pages,
        ImmutableDictionary<Guid, ImmutableHashSet<Guid>> assetReferences,
        Guid? firstPageId)
    {
        Revision = revision;
        _nodes = nodes;
        _parents = parents;
        _pages = pages;
        _assetReferences = assetReferences;
        FirstPageId = firstPageId;
    }

    public long Revision { get; }
    public Guid? FirstPageId { get; }
    public IReadOnlyDictionary<Guid, DocumentNode> Nodes => _nodes;
    public IReadOnlyDictionary<Guid, Guid?> Parents => _parents;
    public IReadOnlyDictionary<Guid, Guid> Pages => _pages;
    public IReadOnlyDictionary<Guid, ImmutableHashSet<Guid>> AssetReferences => _assetReferences;

    public bool TryGetNode(Guid id, out DocumentNode? node) => _nodes.TryGetValue(id, out node);
    public bool TryGetParent(Guid id, out Guid? parentId) => _parents.TryGetValue(id, out parentId);
    public bool TryGetPage(Guid id, out Guid pageId) => _pages.TryGetValue(id, out pageId);

    public bool TryGetAssetReferences(Guid pageNodeId, out IReadOnlySet<Guid>? assetIds)
    {
        var found = _assetReferences.TryGetValue(pageNodeId, out var immutableIds);
        assetIds = immutableIds;
        return found;
    }

    public static DocumentIndex Build(MerdProject project, long revision = 0)
    {
        ArgumentNullException.ThrowIfNull(project);
        var nodes = ImmutableDictionary.CreateBuilder<Guid, DocumentNode>();
        var parents = ImmutableDictionary.CreateBuilder<Guid, Guid?>();
        var pages = ImmutableDictionary.CreateBuilder<Guid, Guid>();
        var assetReferences = ImmutableDictionary.CreateBuilder<Guid, ImmutableHashSet<Guid>>();

        foreach (var root in project.Document.Nodes)
            AddBranch(root, parentId: null, pageId: root.IsPage ? root.Id : null,
                nodes, parents, pages, assetReferences);

        return new DocumentIndex(revision, nodes.ToImmutable(), parents.ToImmutable(), pages.ToImmutable(),
            assetReferences.ToImmutable(), project.Document.FindFirstPage()?.Id);
    }

    public DocumentIndex Update(MerdProject project, DocumentChangeSet changes, long revision)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(revision, Revision);
        if (changes.StructureChanged || changes.AffectsEntireDocument) return Build(project, revision);

        var nodes = _nodes.ToBuilder();
        var parents = _parents.ToBuilder();
        var pages = _pages.ToBuilder();
        var assetReferences = _assetReferences.ToBuilder();

        foreach (var root in project.Document.Nodes)
            RefreshChangedBranch(root, parentId: null, pageId: root.IsPage ? root.Id : null,
                nodes, parents, pages, assetReferences);

        return new DocumentIndex(revision, nodes.ToImmutable(), parents.ToImmutable(), pages.ToImmutable(),
            assetReferences.ToImmutable(), FirstPageId);
    }

    internal DocumentIndex WithRevision(long revision)
        => revision == Revision
            ? this
            : new DocumentIndex(revision, _nodes, _parents, _pages, _assetReferences, FirstPageId);

    private void RefreshChangedBranch(
        DocumentNode node,
        Guid? parentId,
        Guid? pageId,
        ImmutableDictionary<Guid, DocumentNode>.Builder nodes,
        ImmutableDictionary<Guid, Guid?>.Builder parents,
        ImmutableDictionary<Guid, Guid>.Builder pages,
        ImmutableDictionary<Guid, ImmutableHashSet<Guid>>.Builder assetReferences)
    {
        if (_nodes.TryGetValue(node.Id, out var previous) && ReferenceEquals(previous, node)) return;

        nodes[node.Id] = node;
        parents[node.Id] = parentId;
        var effectivePageId = node.IsPage ? node.Id : pageId;
        if (effectivePageId is { } value) pages[node.Id] = value;
        else pages.Remove(node.Id);

        if (node.Page is { } page)
            assetReferences[node.Id] = DocumentAssetReferences.CollectImmutable(page);

        foreach (var child in node.Children)
            RefreshChangedBranch(child, node.Id, effectivePageId, nodes, parents, pages, assetReferences);
    }

    private static void AddBranch(
        DocumentNode node,
        Guid? parentId,
        Guid? pageId,
        ImmutableDictionary<Guid, DocumentNode>.Builder nodes,
        ImmutableDictionary<Guid, Guid?>.Builder parents,
        ImmutableDictionary<Guid, Guid>.Builder pages,
        ImmutableDictionary<Guid, ImmutableHashSet<Guid>>.Builder assetReferences)
    {
        nodes[node.Id] = node;
        parents[node.Id] = parentId;
        var effectivePageId = node.IsPage ? node.Id : pageId;
        if (effectivePageId is { } value) pages[node.Id] = value;
        if (node.Page is { } page)
            assetReferences[node.Id] = DocumentAssetReferences.CollectImmutable(page);
        foreach (var child in node.Children)
            AddBranch(child, node.Id, effectivePageId, nodes, parents, pages, assetReferences);
    }
}
