namespace MERD.Domain.Documents;

public sealed class MerdDocument
{
    public const string FormatIdentifier = "merd-document";
    public const int CurrentFormatVersion = 1;

    public Guid Id { get; set; } = Guid.NewGuid();
    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Title { get; set; } = "Documento senza titolo";
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DocumentSettings Settings { get; set; } = new();
    public List<DocumentNode> Nodes { get; set; } = [];

    public static MerdDocument CreateNew(string title = "Documento senza titolo")
    {
        var chapter = DocumentNode.Chapter("Capitolo 1");
        chapter.Children.Add(DocumentNode.PageNode("Pagina 1"));

        return new MerdDocument
        {
            Title = title,
            Nodes = [chapter]
        };
    }

    public IEnumerable<DocumentNode> Traverse()
    {
        foreach (var node in Nodes)
        {
            foreach (var descendant in Traverse(node))
            {
                yield return descendant;
            }
        }
    }

    public DocumentNode? FindNode(Guid id) => Traverse().FirstOrDefault(node => node.Id == id);

    public DocumentNode? FindFirstPage() => Traverse().FirstOrDefault(node => node.IsPage);

    private static IEnumerable<DocumentNode> Traverse(DocumentNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var descendant in Traverse(child))
            {
                yield return descendant;
            }
        }
    }
}

public sealed class DocumentSettings
{
    public string DefaultFontFamily { get; set; } = "Segoe UI";
    public double DefaultFontSizePt { get; set; } = 11d;
    public bool SpellCheckEnabled { get; set; } = true;
    public int AutosaveSeconds { get; set; } = 20;
    public bool CreateBackupOnSave { get; set; } = true;
}
