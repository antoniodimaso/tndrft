using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MERD.Domain.Documents;

public sealed class MerdDocument
{
    public const string FormatIdentifier = "merd-document";
    public const int CurrentFormatVersion = 9;

    public Guid Id { get; set; } = Guid.NewGuid();
    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Title { get; set; } = "Untitled document";
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DocumentSettings Settings { get; set; } = new();
    public List<PluginDocumentState> PluginStates { get; set; } = [];
    public List<PluginQuarantineEntry> PluginQuarantine { get; set; } = [];
    public Guid? LastActivePageNodeId { get; set; }
    public List<DocumentNode> Nodes { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public static MerdDocument CreateNew(string title = "Untitled document")
    {
        var chapter = DocumentNode.Chapter("Chapter 1");
        chapter.Children.Add(DocumentNode.PageNode("Page 1"));

        return new MerdDocument
        {
            Title = title,
            Nodes = [chapter]
        };
    }

    public IEnumerable<DocumentNode> Traverse()
    {
        var stack = new Stack<DocumentNode>(Nodes.AsEnumerable().Reverse());
        while (stack.TryPop(out var node))
        {
            yield return node;
            for (var index = node.Children.Count - 1; index >= 0; index--)
            {
                stack.Push(node.Children[index]);
            }
        }
    }

    public DocumentNode? FindNode(Guid id) => Traverse().FirstOrDefault(node => node.Id == id);

    public DocumentNode? FindFirstPage() => Traverse().FirstOrDefault(node => node.IsPage);

}

public sealed class PluginDocumentState
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public sealed class PluginQuarantineEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Kind { get; set; } = string.Empty;
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public string Reason { get; set; } = string.Empty;
    public JsonObject Data { get; set; } = [];
}

public sealed class DocumentSettings
{
    public string DefaultFontFamily { get; set; } = "Segoe UI";
    public double DefaultFontSizePt { get; set; } = 11d;
    public bool SpellCheckEnabled { get; set; } = true;
    public bool CreateBackupOnSave { get; set; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
