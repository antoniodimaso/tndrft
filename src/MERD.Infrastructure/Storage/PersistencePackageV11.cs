namespace MERD.Infrastructure.Storage;

internal sealed class MerdManifestV11
{
    public string Format { get; set; } = PersistenceFormatV11.Identifier;
    public int Version { get; set; } = PersistenceFormatV11.Version;
    public DateTimeOffset SavedUtc { get; set; }
    public Guid DocumentId { get; set; }
    public long Revision { get; set; }
    public MerdDatabaseEntryV11 Database { get; set; } = new();
    public List<MerdAssetEntryV11> Assets { get; set; } = [];
    public List<MerdPluginRequirementEntryV11> Plugins { get; set; } = [];
    public MerdValidationMetadataV11 Validation { get; set; } = new();
}

internal sealed class MerdDatabaseEntryV11
{
    public string Entry { get; set; } = PersistenceFormatV11.DatabaseEntryName;
    public long Length { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class MerdAssetEntryV11
{
    public Guid Id { get; set; }
    public string Entry { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string MediaType { get; set; } = "application/octet-stream";
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
}

internal sealed class MerdPluginRequirementEntryV11
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public string Scope { get; set; } = string.Empty;
}

internal sealed class MerdValidationMetadataV11
{
    public string DatabaseSchema { get; set; } = "sqlite-user-version-1";
    public string AssetAddressing { get; set; } = "sha256";
    public string RequiredMigration { get; set; } = "none";
}
