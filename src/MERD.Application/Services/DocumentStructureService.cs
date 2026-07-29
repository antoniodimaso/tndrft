using MERD.Domain.Documents;

namespace MERD.Application.Services;

public sealed class DocumentStructureService(DocumentSession session)
{
    public DocumentNode AddChapter(string title)
    {
        var node = DocumentNode.Chapter(NormalizeTitle(title, "Nuovo capitolo"));
        session.Project.Document.Nodes.Add(node);
        session.MarkDirty();
        return node;
    }

    public DocumentNode AddSubchapter(DocumentNode? parent, string title)
    {
        var target = ResolveContainer(parent);
        var node = DocumentNode.Subchapter(NormalizeTitle(title, "Nuovo sottocapitolo"));
        target.Children.Add(node);
        session.MarkDirty();
        return node;
    }

    public DocumentNode AddPage(DocumentNode? parent, string title)
    {
        var node = DocumentNode.PageNode(NormalizeTitle(title, "Nuova pagina"));
        if (parent is null)
        {
            session.Project.Document.Nodes.Add(node);
        }
        else
        {
            ResolveContainer(parent).Children.Add(node);
        }

        session.MarkDirty();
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
        session.MarkDirty();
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

        if (session.Project.Document.Nodes.Remove(node))
        {
            session.MarkDirty();
            return true;
        }

        foreach (var candidate in session.Project.Document.Traverse().Where(item => item.IsContainer))
        {
            if (candidate.Children.Remove(node))
            {
                session.MarkDirty();
                return true;
            }
        }

        return false;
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


    private static int CountPages(DocumentNode node)
        => (node.IsPage ? 1 : 0) + node.Children.Sum(CountPages);

    private DocumentNode ResolveContainer(DocumentNode? node)
    {
        if (node is null)
        {
            var chapter = session.Project.Document.Nodes.FirstOrDefault(candidate => candidate.Kind == DocumentNodeKind.Chapter);
            return chapter ?? AddChapter("Capitolo 1");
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
