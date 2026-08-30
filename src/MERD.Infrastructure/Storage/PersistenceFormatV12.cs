namespace MERD.Infrastructure.Storage;

internal static class PersistenceFormatV12
{
    public const string Identifier = "merd-document";
    public const int Version = 12;
    public const string HeaderMagic = "MERDV12\0";
    public const string FooterMagic = "MERDV12F";
    public const int HeaderSize = 32;
    public const int RecordHeaderSize = 64;
    public const int FooterSize = 68;
    public const long MaxPackageBytes = 512L * 1024L * 1024L;
    public const long MaxRecordBytes = 128L * 1024L * 1024L;
    public const long CompactionByteThreshold = 256L * 1024L * 1024L;
}

internal enum AppendOnlyRecordType : byte
{
    Metadata = 1,
    Page = 2,
    PluginState = 3,
    Quarantine = 4,
    Asset = 5,
    CommitIndex = 6
}

internal sealed class AppendOnlyProjectMetadata
{
    public string Format { get; set; } = PersistenceFormatV12.Identifier;
    public int Version { get; set; } = PersistenceFormatV12.Version;
    public Guid DocumentId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ModifiedUtc { get; set; }
    public PersistenceDocumentSettingsV10 Settings { get; set; } = new();
    public List<PersistencePluginStateV10> PluginStates { get; set; } = [];
    public List<PersistenceQuarantineV10> PluginQuarantine { get; set; } = [];
    public Guid? LastActivePageNodeId { get; set; }
    public List<AppendOnlyNodeMetadata> Nodes { get; set; } = [];
    public List<AppendOnlyAssetEntry> Assets { get; set; } = [];
    public List<LegacyPluginRequirementEntryV11> Plugins { get; set; } = [];
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; set; }
}

internal sealed class AppendOnlyNodeMetadata
{
    public Guid Id { get; set; }
    public Domain.Documents.DocumentNodeKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public Guid? PageContentId { get; set; }
    public List<AppendOnlyNodeMetadata> Children { get; set; } = [];
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; set; }
}

internal sealed class AppendOnlyPageChunk
{
    public string Format { get; set; } = PersistenceFormatV12.Identifier;
    public int Version { get; set; } = PersistenceFormatV12.Version;
    public Guid NodeId { get; set; }
    public PersistencePageV10 Page { get; set; } = new();
}

internal sealed class AppendOnlyAssetEntry
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string MediaType { get; set; } = "application/octet-stream";
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
}

internal sealed class AppendOnlyCommitIndex
{
    public string Format { get; set; } = PersistenceFormatV12.Identifier;
    public int Version { get; set; } = PersistenceFormatV12.Version;
    public Guid DocumentId { get; set; }
    public long Revision { get; set; }
    public AppendOnlyRecordReference Metadata { get; set; } = new();
    public Dictionary<Guid, AppendOnlyRecordReference> Pages { get; set; } = [];
    public Dictionary<string, AppendOnlyRecordReference> Assets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed class AppendOnlyRecordReference
{
    public AppendOnlyRecordType Type { get; set; }
    public long Offset { get; set; }
    public long TotalLength { get; set; }
    public long Revision { get; set; }
    public long UncompressedLength { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}
