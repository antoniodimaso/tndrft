namespace MERD.Infrastructure.Storage;

internal sealed class MerdManifest
{
    public string Format { get; set; } = "merd-document";
    public int Version { get; set; } = 1;
    public Guid DocumentId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string DocumentEntry { get; set; } = "document.json";
    public DateTimeOffset SavedUtc { get; set; }
    public int StorageLayoutVersion { get; set; } = 1;
    public Guid? RevisionId { get; set; }
    public Guid? ParentRevisionId { get; set; }
    public List<MerdAssetEntry> Assets { get; set; } = [];
    public List<MerdPluginRequirementEntry> Plugins { get; set; } = [];
}

internal sealed class MerdRevisionCommit
{
    public int StorageLayoutVersion { get; set; } = 2;
    public Guid RevisionId { get; set; }
    public Guid? ParentRevisionId { get; set; }
    public string ManifestEntry { get; set; } = string.Empty;
    public long ManifestLength { get; set; }
    public string ManifestSha256 { get; set; } = string.Empty;
    public string DocumentEntry { get; set; } = string.Empty;
    public long DocumentLength { get; set; }
    public string DocumentSha256 { get; set; } = string.Empty;
    public DateTimeOffset SavedUtc { get; set; }
}

internal sealed class MerdAssetEntry
{
    public Guid Id { get; set; }
    public string Entry { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string MediaType { get; set; } = "application/octet-stream";
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
}

internal sealed class MerdPluginRequirementEntry
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public bool Inline { get; set; }
    public string? Scope { get; set; }
}
