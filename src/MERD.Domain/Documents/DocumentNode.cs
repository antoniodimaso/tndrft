using System.Collections.Immutable;

namespace MERD.Domain.Documents;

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
}

public enum DocumentNodeKind
{
    Chapter = 0,
    LegacyChapter = 1,
    Page = 2
}
