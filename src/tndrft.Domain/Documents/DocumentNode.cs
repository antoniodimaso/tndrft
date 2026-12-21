using System.Collections.Immutable;

namespace tndrft.Domain.Documents;

public sealed record DocumentNode
{
    internal DocumentNode() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public DocumentNodeKind Kind { get; internal init; }
    public string Title { get; internal init; } = "Untitled";
    public ImmutableArray<DocumentNode> Children { get; internal init; } = [];
    public PageContent? Page { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }

    public bool IsContainer => Kind is DocumentNodeKind.Chapter or DocumentNodeKind.LegacyChapter;
    public bool IsPage => Kind == DocumentNodeKind.Page;

    public static DocumentNode Chapter(string title) => new() { Kind = DocumentNodeKind.Chapter, Title = title };
    public static DocumentNode PageNode(string title) => new() { Kind = DocumentNodeKind.Page, Title = title, Page = new PageContent() };

    public static DocumentNode Rehydrate(
        Guid id,
        DocumentNodeKind kind,
        string title,
        IEnumerable<DocumentNode>? children = null,
        PageContent? page = null,
        PluginPayload? extensionData = null)
    {
        if (id == Guid.Empty) throw new InvalidDataException("The node identifier cannot be empty.");
        if (!Enum.IsDefined(kind)) throw new InvalidDataException("The node kind is invalid.");
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (kind == DocumentNodeKind.Page && page is null)
            throw new InvalidDataException("A page node must contain page content.");
        if (kind != DocumentNodeKind.Page && page is not null)
            throw new InvalidDataException("A container node cannot contain page content.");
        return new DocumentNode
        {
            Id = id,
            Kind = kind,
            Title = title,
            Children = (children ?? []).ToImmutableArray(),
            Page = page,
            ExtensionData = extensionData
        };
    }

    public DocumentNode WithPage(PageContent page)
        => this with { Page = page ?? throw new ArgumentNullException(nameof(page)) };
    public DocumentNode WithChildren(IEnumerable<DocumentNode> children)
        => this with { Children = children.ToImmutableArray() };
    public DocumentNode WithTree(IEnumerable<DocumentNode> children, PageContent? page)
        => this with { Children = children.ToImmutableArray(), Page = page };
    public DocumentNode WithTitleAndChildren(string title, IEnumerable<DocumentNode> children)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return this with { Title = title, Children = children.ToImmutableArray() };
    }
}

public enum DocumentNodeKind
{
    Chapter = 0,
    LegacyChapter = 1,
    Page = 2
}
