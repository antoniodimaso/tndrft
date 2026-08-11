using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Documents;

namespace MERD.Application.Services;

public enum DocumentNodeMovePlacement
{
    Before,
    Inside,
    After,
    Root
}

/// <summary>
/// Typed structural operations for the active document. Callers may retain node
/// objects for presentation, but every mutation is resolved by identifier inside
/// an isolated DocumentSession command.
/// </summary>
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
        return CanMove(session.Project, node.Id, target?.Id, placement);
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
            && session.Index.TryGetNode(id, out var parent)
            ? parent
            : null;
    }

    private DocumentNode Add(Guid? parentId, string title, bool page)
    {
        var result = session.Execute(new AddNodeCommand(parentId, title, page));
        if (!result.Succeeded || result.Value is null)
            throw new InvalidOperationException(result.Error ?? "The document node could not be added.");
        return result.Value;
    }

    private static DocumentNode ResolveContainer(MerdProject project, Guid? nodeId)
    {
        var node = nodeId is { } id ? project.Document.FindNode(id) : null;
        if (node?.IsContainer == true) return node;
        if (node is not null)
        {
            var parent = FindParent(project, node.Id);
            if (parent is not null) return parent;
        }
        var chapter = project.Document.Nodes.FirstOrDefault(candidate => candidate.Kind == DocumentNodeKind.Chapter);
        if (chapter is not null) return chapter;
        chapter = DocumentNode.Chapter("Chapter 1");
        project.Document.Nodes.Add(chapter);
        return chapter;
    }

    private static DocumentNode? FindParent(MerdProject project, Guid childId)
        => project.Document.Traverse()
            .Where(node => node.IsContainer)
            .FirstOrDefault(node => node.Children.Any(child => child.Id == childId));

    private static List<DocumentNode>? FindOwningCollection(MerdProject project, Guid nodeId)
    {
        if (project.Document.Nodes.Any(node => node.Id == nodeId)) return project.Document.Nodes;
        return project.Document.Traverse()
            .Where(node => node.IsContainer)
            .Select(node => node.Children)
            .FirstOrDefault(children => children.Any(child => child.Id == nodeId));
    }

    private static bool CanMove(
        MerdProject project,
        Guid nodeId,
        Guid? targetId,
        DocumentNodeMovePlacement placement)
    {
        var node = project.Document.FindNode(nodeId);
        var target = targetId is { } id ? project.Document.FindNode(id) : null;
        if (node is null || FindOwningCollection(project, nodeId) is null || nodeId == targetId) return false;
        if (target is not null && Contains(node, target.Id)) return false;
        return placement switch
        {
            DocumentNodeMovePlacement.Root => targetId is null,
            DocumentNodeMovePlacement.Inside => target?.IsContainer == true,
            DocumentNodeMovePlacement.Before or DocumentNodeMovePlacement.After =>
                target is not null && FindOwningCollection(project, target.Id) is not null,
            _ => false
        };
    }

    private static bool Contains(DocumentNode ancestor, Guid candidateId)
    {
        var stack = new Stack<DocumentNode>(ancestor.Children);
        while (stack.TryPop(out var child))
        {
            if (child.Id == candidateId) return true;
            foreach (var descendant in child.Children) stack.Push(descendant);
        }
        return false;
    }

    private static int CountPages(DocumentNode node)
    {
        var count = 0;
        var stack = new Stack<DocumentNode>();
        stack.Push(node);
        while (stack.TryPop(out var current))
        {
            if (current.IsPage) count++;
            foreach (var child in current.Children) stack.Push(child);
        }
        return count;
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

        public OperationResult<DocumentNode> Execute(MerdProject project)
        {
            var node = page ? DocumentNode.PageNode(title) : DocumentNode.Chapter(title);
            if (!page && parentId is null)
            {
                project.Document.Nodes.Add(node);
            }
            else
            {
                ResolveContainer(project, parentId).Children.Add(node);
            }
            return OperationResult.Success(node);
        }
    }

    private sealed class RenameNodeCommand(Guid nodeId, string title) : IDocumentCommand<bool>
    {
        public bool ChangesStructure => true;

        public OperationResult<bool> Execute(MerdProject project)
        {
            var node = project.Document.FindNode(nodeId);
            if (node is null) return OperationResult.Failure<bool>("The document node no longer exists.");
            if (string.Equals(node.Title, title, StringComparison.Ordinal)) return OperationResult.Failure<bool>("The title did not change.");
            node.Title = title;
            return OperationResult.Success(true);
        }
    }

    private sealed class DeleteNodeCommand(Guid nodeId) : IDocumentCommand<bool>
    {
        public bool ChangesStructure => true;

        public OperationResult<bool> Execute(MerdProject project)
        {
            var node = project.Document.FindNode(nodeId);
            if (node is null) return OperationResult.Failure<bool>("The document node no longer exists.");
            var totalPages = project.Document.Traverse().Count(item => item.IsPage);
            if (CountPages(node) >= totalPages) return OperationResult.Failure<bool>("The last page cannot be deleted.");
            var owner = FindOwningCollection(project, nodeId);
            if (owner is null || !owner.Remove(node)) return OperationResult.Failure<bool>("The document node could not be removed.");
            DocumentAssetReferences.RemoveUnreferenced(project);
            return OperationResult.Success(true);
        }
    }

    private sealed class MoveNodeCommand(
        Guid nodeId,
        Guid? targetId,
        DocumentNodeMovePlacement placement) : IDocumentCommand<bool>
    {
        public bool ChangesStructure => true;

        public OperationResult<bool> Execute(MerdProject project)
        {
            if (!CanMove(project, nodeId, targetId, placement))
                return OperationResult.Failure<bool>("The requested document move is not valid.");
            var node = project.Document.FindNode(nodeId)!;
            var target = targetId is { } id ? project.Document.FindNode(id) : null;
            var source = FindOwningCollection(project, nodeId)!;
            List<DocumentNode> destination;
            int destinationIndex;
            switch (placement)
            {
                case DocumentNodeMovePlacement.Root:
                    destination = project.Document.Nodes;
                    destinationIndex = destination.Count;
                    break;
                case DocumentNodeMovePlacement.Inside:
                    destination = target!.Children;
                    destinationIndex = destination.Count;
                    break;
                case DocumentNodeMovePlacement.Before:
                case DocumentNodeMovePlacement.After:
                    destination = FindOwningCollection(project, target!.Id)!;
                    destinationIndex = destination.FindIndex(item => item.Id == target.Id);
                    if (placement == DocumentNodeMovePlacement.After) destinationIndex++;
                    break;
                default:
                    return OperationResult.Failure<bool>("The requested document move is not valid.");
            }
            var sourceIndex = source.FindIndex(item => item.Id == nodeId);
            if (ReferenceEquals(source, destination) && sourceIndex < destinationIndex) destinationIndex--;
            if (ReferenceEquals(source, destination) && sourceIndex == destinationIndex)
                return OperationResult.Failure<bool>("The document node is already at that position.");
            source.RemoveAt(sourceIndex);
            destination.Insert(Math.Clamp(destinationIndex, 0, destination.Count), node);
            return OperationResult.Success(true);
        }
    }
}
