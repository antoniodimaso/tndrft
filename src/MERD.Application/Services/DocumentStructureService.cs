using MERD.Domain.Documents;

namespace MERD.Application.Services;

public enum DocumentNodeMovePlacement
{
    Before,
    Inside,
    After,
    Root
}

public sealed class DocumentStructureService(DocumentSession session)
{
    public DocumentNode AddChapter(DocumentNode? parent, string title)
    {
        var node = DocumentNode.Chapter(NormalizeTitle(title, "New chapter"));
        if (parent is null)
        {
            session.Project.Document.Nodes.Add(node);
        }
        else
        {
            ResolveContainer(parent).Children.Add(node);
        }

        session.MarkStructureChanged();
        return node;
    }

    public DocumentNode AddPage(DocumentNode? parent, string title)
    {
        var node = DocumentNode.PageNode(NormalizeTitle(title, "New page"));
        if (parent is null)
        {
            session.Project.Document.Nodes.Add(node);
        }
        else
        {
            ResolveContainer(parent).Children.Add(node);
        }

        session.MarkStructureChanged();
        return node;
    }

    public bool Rename(DocumentNode node, string title)
    {
        var normalized = NormalizeTitle(title, node.Title);
        if (string.Equals(normalized, node.Title, StringComparison.Ordinal))
        {
            return false;
        }

        node.Title = normalized;
        session.MarkStructureChanged();
        return true;
    }

    public bool Delete(DocumentNode node)
    {
        var totalPages = session.Project.Document.Traverse().Count(item => item.IsPage);
        var removedPages = CountPages(node);
        if (removedPages >= totalPages)
        {
            return false;
        }

        var owner = FindOwningCollection(node);
        if (owner is null || !owner.Remove(node))
        {
            return false;
        }

        DocumentAssetReferences.RemoveUnreferenced(session.Project);
        session.MarkStructureChanged();
        return true;
    }

    public bool CanMove(DocumentNode node, DocumentNode? target, DocumentNodeMovePlacement placement)
    {
        if (FindOwningCollection(node) is null || ReferenceEquals(node, target))
        {
            return false;
        }

        if (target is not null && Contains(node, target))
        {
            return false;
        }

        return placement switch
        {
            DocumentNodeMovePlacement.Root => target is null,
            DocumentNodeMovePlacement.Inside => target?.IsContainer == true,
            DocumentNodeMovePlacement.Before or DocumentNodeMovePlacement.After =>
                target is not null && FindOwningCollection(target) is not null,
            _ => false
        };
    }

    public bool Move(DocumentNode node, DocumentNode? target, DocumentNodeMovePlacement placement)
    {
        if (!CanMove(node, target, placement))
        {
            return false;
        }

        var source = FindOwningCollection(node)!;
        List<DocumentNode> destination;
        int destinationIndex;

        switch (placement)
        {
            case DocumentNodeMovePlacement.Root:
                destination = session.Project.Document.Nodes;
                destinationIndex = destination.Count;
                break;

            case DocumentNodeMovePlacement.Inside:
                destination = target!.Children;
                destinationIndex = destination.Count;
                break;

            case DocumentNodeMovePlacement.Before:
            case DocumentNodeMovePlacement.After:
                destination = FindOwningCollection(target!)!;
                destinationIndex = destination.IndexOf(target!);
                if (placement == DocumentNodeMovePlacement.After)
                {
                    destinationIndex++;
                }
                break;

            default:
                return false;
        }

        var sourceIndex = source.IndexOf(node);
        if (sourceIndex < 0)
        {
            return false;
        }

        if (ReferenceEquals(source, destination) && sourceIndex < destinationIndex)
        {
            destinationIndex--;
        }

        if (ReferenceEquals(source, destination) && sourceIndex == destinationIndex)
        {
            return false;
        }

        source.RemoveAt(sourceIndex);
        destinationIndex = Math.Clamp(destinationIndex, 0, destination.Count);
        destination.Insert(destinationIndex, node);
        session.MarkStructureChanged();
        return true;
    }

    public DocumentNode? FindParent(DocumentNode child)
    {
        foreach (var node in session.Project.Document.Traverse().Where(node => node.IsContainer))
        {
            if (node.Children.Contains(child))
            {
                return node;
            }
        }

        return null;
    }

    private List<DocumentNode>? FindOwningCollection(DocumentNode node)
    {
        if (session.Project.Document.Nodes.Contains(node))
        {
            return session.Project.Document.Nodes;
        }

        foreach (var candidate in session.Project.Document.Traverse().Where(item => item.IsContainer))
        {
            if (candidate.Children.Contains(node))
            {
                return candidate.Children;
            }
        }

        return null;
    }

    private static bool Contains(DocumentNode ancestor, DocumentNode candidate)
    {
        var stack = new Stack<DocumentNode>(ancestor.Children);
        while (stack.TryPop(out var child))
        {
            if (ReferenceEquals(child, candidate))
            {
                return true;
            }
            foreach (var descendant in child.Children)
            {
                stack.Push(descendant);
            }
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

    private DocumentNode ResolveContainer(DocumentNode? node)
    {
        if (node is null)
        {
            var chapter = session.Project.Document.Nodes.FirstOrDefault(candidate => candidate.Kind == DocumentNodeKind.Chapter);
            return chapter ?? AddChapter(null, "Chapter 1");
        }

        if (node.IsContainer)
        {
            return node;
        }

        return FindParent(node) ?? ResolveContainer(null);
    }

    private static string NormalizeTitle(string value, string fallback)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            return fallback;
        }

        return trimmed.Length <= 240 ? trimmed : trimmed[..240];
    }
}
