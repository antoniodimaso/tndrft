using System.Collections.Immutable;

namespace tndrft.Domain.Documents;

public sealed record ProjectDocument
{
    internal ProjectDocument() { }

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

    public static ProjectDocument CreateNew(string title = "Untitled document")
    {
        var page = DocumentNode.PageNode("Page 1");
        var chapter = DocumentNode.Chapter("Chapter 1") with { Children = [page] };
        return new ProjectDocument { Title = title, Nodes = [chapter] };
    }

    public static ProjectDocument Rehydrate(
        Guid id,
        string title,
        DateTimeOffset createdUtc,
        DateTimeOffset modifiedUtc,
        DocumentSettings settings,
        IEnumerable<PluginDocumentState>? pluginStates,
        IEnumerable<PluginQuarantineEntry>? pluginQuarantine,
        Guid? lastActivePageNodeId,
        IEnumerable<DocumentNode>? nodes,
        PluginPayload? extensionData = null)
    {
        if (id == Guid.Empty) throw new InvalidDataException("The document identifier cannot be empty.");
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(settings);
        return new ProjectDocument
        {
            Id = id,
            Title = title,
            CreatedUtc = createdUtc,
            ModifiedUtc = modifiedUtc,
            Settings = settings,
            PluginStates = (pluginStates ?? []).ToImmutableArray(),
            PluginQuarantine = (pluginQuarantine ?? []).ToImmutableArray(),
            LastActivePageNodeId = lastActivePageNodeId,
            Nodes = (nodes ?? []).ToImmutableArray(),
            ExtensionData = extensionData
        };
    }

    public ProjectDocument WithNodes(IEnumerable<DocumentNode> nodes)
        => this with { Nodes = nodes.ToImmutableArray() };
    public ProjectDocument WithPluginStates(IEnumerable<PluginDocumentState> states)
        => this with { PluginStates = states.ToImmutableArray() };
    public ProjectDocument WithPluginQuarantine(IEnumerable<PluginQuarantineEntry> entries)
        => this with { PluginQuarantine = entries.ToImmutableArray() };
    public ProjectDocument WithPluginContent(
        IEnumerable<PluginDocumentState> states,
        IEnumerable<DocumentNode> nodes,
        IEnumerable<PluginQuarantineEntry> quarantine)
        => this with
        {
            PluginStates = states.ToImmutableArray(),
            Nodes = nodes.ToImmutableArray(),
            PluginQuarantine = quarantine.ToImmutableArray()
        };
    public ProjectDocument WithLastActivePage(Guid? pageNodeId)
        => this with { LastActivePageNodeId = pageNodeId };
    public ProjectDocument WithTimestamps(DateTimeOffset createdUtc, DateTimeOffset modifiedUtc)
        => this with { CreatedUtc = createdUtc, ModifiedUtc = modifiedUtc };
    public ProjectDocument WithModifiedUtc(DateTimeOffset modifiedUtc)
        => this with { ModifiedUtc = modifiedUtc };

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

    public static PluginDocumentState Create(
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginPayload data,
        IEnumerable<Guid>? assetIds = null,
        PluginPayload? extensionData = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeId);
        ArgumentOutOfRangeException.ThrowIfLessThan(schemaVersion, 1);
        ArgumentNullException.ThrowIfNull(data);
        return new PluginDocumentState
        {
            PluginId = pluginId,
            TypeId = typeId,
            SchemaVersion = schemaVersion,
            Data = data,
            AssetIds = (assetIds ?? []).ToImmutableArray(),
            ExtensionData = extensionData
        };
    }

    public PluginDocumentState WithPayload(PluginPayload data, int schemaVersion)
        => Create(PluginId, TypeId, schemaVersion, data, AssetIds, ExtensionData);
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
    public tndrft.Domain.Blocks.PluginRecoveryRepresentation? RecoveryRepresentation { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }

    public static PluginQuarantineEntry Create(
        Guid id,
        PluginQuarantineScope scope,
        Guid? contentId,
        string pluginId,
        string typeId,
        int schemaVersion,
        string reason,
        PluginPayload data,
        IEnumerable<Guid>? assetIds = null,
        tndrft.Domain.Blocks.PluginRecoveryRepresentation? recoveryRepresentation = null,
        PluginPayload? extensionData = null)
    {
        if (id == Guid.Empty) throw new ArgumentException("The quarantine identifier cannot be empty.", nameof(id));
        if (!Enum.IsDefined(scope)) throw new ArgumentOutOfRangeException(nameof(scope));
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeId);
        ArgumentOutOfRangeException.ThrowIfLessThan(schemaVersion, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(data);
        return new PluginQuarantineEntry
        {
            Id = id,
            Scope = scope,
            ContentId = contentId,
            PluginId = pluginId,
            TypeId = typeId,
            SchemaVersion = schemaVersion,
            Reason = reason,
            Data = data,
            AssetIds = (assetIds ?? []).ToImmutableArray(),
            RecoveryRepresentation = recoveryRepresentation,
            ExtensionData = extensionData
        };
    }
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

    public static DocumentSettings Create(
        string defaultFontFamily = "Segoe UI",
        double defaultFontSizePt = 11d,
        bool spellCheckEnabled = true,
        bool createBackupOnSave = true,
        PluginPayload? extensionData = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultFontFamily);
        if (!double.IsFinite(defaultFontSizePt) || defaultFontSizePt <= 0)
            throw new ArgumentOutOfRangeException(nameof(defaultFontSizePt));
        return new DocumentSettings
        {
            DefaultFontFamily = defaultFontFamily,
            DefaultFontSizePt = defaultFontSizePt,
            SpellCheckEnabled = spellCheckEnabled,
            CreateBackupOnSave = createBackupOnSave,
            ExtensionData = extensionData
        };
    }
}
