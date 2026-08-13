using System.Collections.Immutable;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Documents;

namespace MERD.Application.Services;

public enum DocumentNodeMovePlacement { Before, Inside, After, Root }

/// <summary>Structural operations expressed as atomic immutable document commands.</summary>
public sealed class DocumentStructureService(DocumentSession session)
{
    public DocumentNode AddChapter(DocumentNode? parent, string title)
        => Add(parent?.Id, NormalizeTitle(title, "New chapter"), page: false);
    public DocumentNode AddPage(DocumentNode? parent, string title)
        => Add(parent?.Id, NormalizeTitle(title, "New page"), page: true);

    public bool Rename(DocumentNode node, string title)
    {
        ArgumentNullException.ThrowIfNull(node);
        var result = session.Execute(new RenameNodeCommand(node.Id, NormalizeTitle(title, node.Title)));
        return result.Succeeded && result.Value;
    }

    public bool Delete(DocumentNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var result = session.Execute(new DeleteNodeCommand(node.Id));
        return result.Succeeded && result.Value;
    }

    public bool CanMove(DocumentNode node, DocumentNode? target, DocumentNodeMovePlacement placement)
    {
        ArgumentNullException.ThrowIfNull(node);
        return DocumentTreeEditor.Create(session.Snapshot.MaterializeForPersistence()).CanMove(node.Id, target?.Id, placement);
    }

    public bool Move(DocumentNode node, DocumentNode? target, DocumentNodeMovePlacement placement)
    {
        ArgumentNullException.ThrowIfNull(node);
        var result = session.Execute(new MoveNodeCommand(node.Id, target?.Id, placement));
        return result.Succeeded && result.Value;
    }

    public DocumentNode? FindParent(DocumentNode child)
    {
        ArgumentNullException.ThrowIfNull(child);
        return session.Index.TryGetParent(child.Id, out var parentId) && parentId is { } id
            && session.Index.TryGetNode(id, out var parent) ? parent : null;
    }

    private DocumentNode Add(Guid? parentId, string title, bool page)
    {
        var result = session.Execute(new AddNodeCommand(parentId, title, page));
        if (!result.Succeeded || result.Value is null)
            throw new InvalidOperationException(result.Error ?? "The document node could not be added.");
        return result.Value;
    }

    private static string NormalizeTitle(string value, string fallback)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return fallback;
        return trimmed.Length <= 240 ? trimmed : trimmed[..240];
    }

    private sealed class AddNodeCommand(Guid? parentId, string title, bool page) : IDocumentCommand<DocumentNode>
    {
        public bool ChangesStructure => true;
        public DocumentCommandResult<DocumentNode> Execute(MerdProject project)
        {
            var editor = DocumentTreeEditor.Create(project);
            var node = page ? DocumentNode.PageNode(title) : DocumentNode.Chapter(title);
            editor.Add(parentId, node, page);
            return DocumentCommandResult<DocumentNode>.Success(editor.Apply(project), node);
        }
    }

    private sealed class RenameNodeCommand(Guid nodeId, string title) : IDocumentCommand<bool>
    {
        public bool ChangesStructure => true;
        public DocumentCommandResult<bool> Execute(MerdProject project)
        {
            var editor = DocumentTreeEditor.Create(project);
            if (!editor.TryGet(nodeId, out var node)) return DocumentCommandResult<bool>.Failure(project, "The document node no longer exists.");
            if (string.Equals(node.Title, title, StringComparison.Ordinal)) return DocumentCommandResult<bool>.Failure(project, "The title did not change.");
            node.Title = title;
            return DocumentCommandResult<bool>.Success(editor.Apply(project), true);
        }
    }

    private sealed class DeleteNodeCommand(Guid nodeId) : IDocumentCommand<bool>
    {
        public bool ChangesStructure => true;
        public DocumentCommandResult<bool> Execute(MerdProject project)
        {
            var editor = DocumentTreeEditor.Create(project);
            if (!editor.TryGet(nodeId, out var node)) return DocumentCommandResult<bool>.Failure(project, "The document node no longer exists.");
            if (node.CountPages() >= editor.PageCount) return DocumentCommandResult<bool>.Failure(project, "The last page cannot be deleted.");
            if (!editor.Remove(nodeId)) return DocumentCommandResult<bool>.Failure(project, "The document node could not be removed.");
            return DocumentCommandResult<bool>.Success(DocumentAssetReferences.RemoveUnreferenced(editor.Apply(project)), true);
        }
    }

    private sealed class MoveNodeCommand(Guid nodeId, Guid? targetId, DocumentNodeMovePlacement placement) : IDocumentCommand<bool>
    {
        public bool ChangesStructure => true;
        public DocumentCommandResult<bool> Execute(MerdProject project)
        {
            var editor = DocumentTreeEditor.Create(project);
            if (!editor.CanMove(nodeId, targetId, placement))
                return DocumentCommandResult<bool>.Failure(project, "The requested document move is not valid.");
            if (!editor.Move(nodeId, targetId, placement))
                return DocumentCommandResult<bool>.Failure(project, "The document node is already at that position.");
            return DocumentCommandResult<bool>.Success(editor.Apply(project), true);
        }
    }

    private sealed class DocumentTreeEditor
    {
        private readonly List<MutableNode> _roots;
        private readonly Dictionary<Guid, MutableNode> _nodes;
        private readonly Dictionary<Guid, List<MutableNode>> _owners;

        private DocumentTreeEditor(List<MutableNode> roots)
        {
            _roots = roots;
            _nodes = new();
            _owners = new();
            Index(roots);
        }

        public int PageCount => _nodes.Values.Count(node => node.Source.IsPage);
        public static DocumentTreeEditor Create(MerdProject project)
            => new(project.Document.Nodes.Select(MutableNode.From).ToList());
        public bool TryGet(Guid id, out MutableNode node) => _nodes.TryGetValue(id, out node!);

        public void Add(Guid? requestedParentId, DocumentNode node, bool page)
        {
            var added = MutableNode.From(node);
            if (!page && requestedParentId is null) _roots.Add(added);
            else
            {
                var container = ResolveContainer(requestedParentId);
                container.Children.Add(added);
            }
            Reindex();
        }

        public bool Remove(Guid id)
        {
            if (!_nodes.TryGetValue(id, out var node) || !_owners.TryGetValue(id, out var owner)) return false;
            var removed = owner.Remove(node);
            if (removed) Reindex();
            return removed;
        }

        public bool CanMove(Guid id, Guid? targetId, DocumentNodeMovePlacement placement)
        {
            if (!_nodes.TryGetValue(id, out var node) || !_owners.ContainsKey(id) || id == targetId) return false;
            if (targetId is { } target && (!_nodes.TryGetValue(target, out var targetNode) || node.Contains(target))) return false;
            return placement switch
            {
                DocumentNodeMovePlacement.Root => targetId is null,
                DocumentNodeMovePlacement.Inside => targetId is { } inside && _nodes[inside].Source.IsContainer,
                DocumentNodeMovePlacement.Before or DocumentNodeMovePlacement.After => targetId is { } sibling && _owners.ContainsKey(sibling),
                _ => false
            };
        }

        public bool Move(Guid id, Guid? targetId, DocumentNodeMovePlacement placement)
        {
            var node = _nodes[id];
            var source = _owners[id];
            List<MutableNode> destination;
            var index = 0;
            switch (placement)
            {
                case DocumentNodeMovePlacement.Root:
                    destination = _roots; index = destination.Count; break;
                case DocumentNodeMovePlacement.Inside:
                    destination = _nodes[targetId!.Value].Children; index = destination.Count; break;
                default:
                    destination = _owners[targetId!.Value];
                    index = destination.FindIndex(item => item.Source.Id == targetId.Value);
                    if (placement == DocumentNodeMovePlacement.After) index++;
                    break;
            }
            var sourceIndex = source.IndexOf(node);
            if (ReferenceEquals(source, destination) && sourceIndex < index) index--;
            if (ReferenceEquals(source, destination) && sourceIndex == index) return false;
            source.RemoveAt(sourceIndex);
            destination.Insert(Math.Clamp(index, 0, destination.Count), node);
            Reindex();
            return true;
        }

        public MerdProject Apply(MerdProject project)
            => project with { Document = project.Document with { Nodes = _roots.Select(node => node.Freeze()).ToImmutableArray() } };

        private MutableNode ResolveContainer(Guid? requested)
        {
            if (requested is { } id && _nodes.TryGetValue(id, out var selected))
            {
                if (selected.Source.IsContainer) return selected;
                if (_owners.TryGetValue(id, out var siblings))
                {
                    var parent = _nodes.Values.FirstOrDefault(candidate => ReferenceEquals(candidate.Children, siblings));
                    if (parent is not null) return parent;
                }
            }
            var chapter = _roots.FirstOrDefault(candidate => candidate.Source.Kind == DocumentNodeKind.Chapter);
            if (chapter is not null) return chapter;
            chapter = MutableNode.From(DocumentNode.Chapter("Chapter 1"));
            _roots.Add(chapter);
            Reindex();
            return chapter;
        }

        private void Reindex() { _nodes.Clear(); _owners.Clear(); Index(_roots); }
        private void Index(List<MutableNode> children)
        {
            foreach (var node in children)
            {
                _nodes[node.Source.Id] = node;
                _owners[node.Source.Id] = children;
                Index(node.Children);
            }
        }
    }

    private sealed class MutableNode
    {
        private MutableNode(DocumentNode source, List<MutableNode> children) { Source = source; Children = children; Title = source.Title; }
        public DocumentNode Source { get; }
        public string Title { get; set; }
        public List<MutableNode> Children { get; }
        public static MutableNode From(DocumentNode source) => new(source, source.Children.Select(From).ToList());
        public bool Contains(Guid id) => Children.Any(child => child.Source.Id == id || child.Contains(id));
        public int CountPages() => (Source.IsPage ? 1 : 0) + Children.Sum(child => child.CountPages());
        public DocumentNode Freeze() => Source with { Title = Title, Children = Children.Select(child => child.Freeze()).ToImmutableArray() };
    }
}
