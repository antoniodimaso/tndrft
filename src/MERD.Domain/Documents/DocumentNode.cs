using System.Text.Json;
using System.Text.Json.Serialization;

namespace MERD.Domain.Documents;

public sealed class DocumentNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DocumentNodeKind Kind { get; set; }
    public string Title { get; set; } = "Untitled";
    public List<DocumentNode> Children { get; set; } = [];
    public PageContent? Page { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public bool IsContainer => Kind is DocumentNodeKind.Chapter or DocumentNodeKind.LegacyChapter;
    public bool IsPage => Kind == DocumentNodeKind.Page;

    public static DocumentNode Chapter(string title) => new()
    {
        Kind = DocumentNodeKind.Chapter,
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
    Chapter = 0,
    // Retained only so documents created before 0.2.8 keep loading.
    LegacyChapter = 1,
    Page = 2
}
