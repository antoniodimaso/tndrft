using System.Collections.Immutable;

namespace MERD.Domain.Documents;

public sealed record MerdDocument
{
    internal MerdDocument() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public string Title { get; internal init; } = "Untitled document";
    public DateTimeOffset CreatedUtc { get; internal init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedUtc { get; internal init; } = DateTimeOffset.UtcNow;
    public DocumentSettings Settings { get; internal init; } = new();
    public ImmutableArray<PluginDocumentState> PluginStates { get; internal init; } = [];
    public ImmutableArray<PluginQuarantineEntry> PluginQuarantine { get; internal init; } = [];
    public Guid? LastActivePageNodeId { get; internal init; }
    public ImmutableArray<DocumentNode> Nodes { get; internal init; } = [];
    public PluginPayload? ExtensionData { get; internal init; }

    public static MerdDocument CreateNew(string title = "Untitled document")
    {
        var page = DocumentNode.PageNode("Page 1");
        var chapter = DocumentNode.Chapter("Chapter 1") with { Children = [page] };
        return new MerdDocument { Title = title, Nodes = [chapter] };
    }

    public IEnumerable<DocumentNode> Traverse()
    {
        var stack = new Stack<DocumentNode>(Nodes.Reverse());
        while (stack.TryPop(out var node))
        {
            yield return node;
            for (var index = node.Children.Length - 1; index >= 0; index--) stack.Push(node.Children[index]);
        }
    }

    public DocumentNode? FindNode(Guid id) => Traverse().FirstOrDefault(node => node.Id == id);
    public DocumentNode? FindFirstPage() => Traverse().FirstOrDefault(node => node.IsPage);
}

public sealed record PluginDocumentState
{
    internal PluginDocumentState() { }

    public string PluginId { get; internal init; } = string.Empty;
    public string TypeId { get; internal init; } = string.Empty;
    public int SchemaVersion { get; internal init; } = 1;
    public PluginPayload Data { get; internal init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; internal init; } = [];
    public PluginPayload? ExtensionData { get; internal init; }
}

public sealed record PluginQuarantineEntry
{
    internal PluginQuarantineEntry() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public PluginQuarantineScope Scope { get; internal init; }
    public Guid? ContentId { get; internal init; }
    public string PluginId { get; internal init; } = string.Empty;
    public string TypeId { get; internal init; } = string.Empty;
    public int SchemaVersion { get; internal init; }
    public string Reason { get; internal init; } = string.Empty;
    public PluginPayload Data { get; internal init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; internal init; } = [];
    public MERD.Domain.Blocks.PluginContentFallback? Fallback { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }
}

public enum PluginQuarantineScope
{
    DocumentState,
    Block,
    Inline
}

public sealed record DocumentSettings
{
    internal DocumentSettings() { }

    public string DefaultFontFamily { get; internal init; } = "Segoe UI";
    public double DefaultFontSizePt { get; internal init; } = 11d;
    public bool SpellCheckEnabled { get; internal init; } = true;
    public bool CreateBackupOnSave { get; internal init; } = true;
    public PluginPayload? ExtensionData { get; internal init; }
}
