using System.Collections.Immutable;
using MERD.Plugin.SDK;

namespace MERD.Domain.Documents;

public sealed record DocumentNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DocumentNodeKind Kind { get; init; }
    public string Title { get; init; } = "Untitled";
    public ImmutableArray<DocumentNode> Children { get; init; } = [];
    public PageContent? Page { get; init; }
    public PluginPayload? ExtensionData { get; init; }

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
