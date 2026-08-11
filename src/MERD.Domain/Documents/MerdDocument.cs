using System.Collections.Immutable;
using MERD.Plugin.SDK;

namespace MERD.Domain.Documents;

public sealed record MerdDocument
{
    public const string FormatIdentifier = "merd-document";
    public const int CurrentFormatVersion = 9;

    public Guid Id { get; init; } = Guid.NewGuid();
    public int FormatVersion { get; init; } = CurrentFormatVersion;
    public string Title { get; init; } = "Untitled document";
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DocumentSettings Settings { get; init; } = new();
    public ImmutableArray<PluginDocumentState> PluginStates { get; init; } = [];
    public ImmutableArray<PluginQuarantineEntry> PluginQuarantine { get; init; } = [];
    public Guid? LastActivePageNodeId { get; init; }
    public ImmutableArray<DocumentNode> Nodes { get; init; } = [];
    public PluginPayload? ExtensionData { get; init; }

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
    public string PluginId { get; init; } = string.Empty;
    public string TypeId { get; init; } = string.Empty;
    public int SchemaVersion { get; init; } = 1;
    public PluginPayload Data { get; init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; init; } = [];
    public PluginPayload? ExtensionData { get; init; }
}

public sealed record PluginQuarantineEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Kind { get; init; } = string.Empty;
    public string PluginId { get; init; } = string.Empty;
    public string TypeId { get; init; } = string.Empty;
    public int SchemaVersion { get; init; }
    public string Reason { get; init; } = string.Empty;
    public PluginPayload Data { get; init; } = PluginPayload.EmptyObject;
}

public sealed record DocumentSettings
{
    public string DefaultFontFamily { get; init; } = "Segoe UI";
    public double DefaultFontSizePt { get; init; } = 11d;
    public bool SpellCheckEnabled { get; init; } = true;
    public bool CreateBackupOnSave { get; init; } = true;
    public PluginPayload? ExtensionData { get; init; }
}
