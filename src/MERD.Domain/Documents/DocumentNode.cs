namespace MERD.Domain.Documents;

public sealed class DocumentNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DocumentNodeKind Kind { get; set; }
    public string Title { get; set; } = "Senza titolo";
    public List<DocumentNode> Children { get; set; } = [];
    public PageContent? Page { get; set; }

    public bool IsContainer => Kind is DocumentNodeKind.Chapter or DocumentNodeKind.Subchapter;
    public bool IsPage => Kind == DocumentNodeKind.Page;

    public static DocumentNode Chapter(string title) => new()
    {
        Kind = DocumentNodeKind.Chapter,
        Title = title
    };

    public static DocumentNode Subchapter(string title) => new()
    {
        Kind = DocumentNodeKind.Subchapter,
        Title = title
    };

    public static DocumentNode PageNode(string title) => new()
    {
        Kind = DocumentNodeKind.Page,
        Title = title,
        Page = new PageContent()
    };
}

public enum DocumentNodeKind
{
    Chapter,
    Subchapter,
    Page
}
