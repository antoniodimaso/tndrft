namespace MERD.Infrastructure.Storage;

internal sealed class LegacyPackageManifestV11
{
    public string Format { get; set; } = PersistenceFormatV11.Identifier;
    public int Version { get; set; } = PersistenceFormatV11.Version;
    public DateTimeOffset SavedUtc { get; set; }
    public Guid DocumentId { get; set; }
    public long Revision { get; set; }
    public LegacyDatabaseEntryV11 Database { get; set; } = new();
    public List<LegacyAssetEntryV11> Assets { get; set; } = [];
    public List<LegacyPluginRequirementEntryV11> Plugins { get; set; } = [];
    public LegacyValidationMetadataV11 Validation { get; set; } = new();
}

internal sealed class LegacyDatabaseEntryV11
{
    public string Entry { get; set; } = PersistenceFormatV11.DatabaseEntryName;
    public long Length { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class LegacyAssetEntryV11
{
    public Guid Id { get; set; }
    public string Entry { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string MediaType { get; set; } = "application/octet-stream";
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
}

internal sealed class LegacyPluginRequirementEntryV11
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public string Scope { get; set; } = string.Empty;
}

internal sealed class LegacyValidationMetadataV11
{
    public string DatabaseSchema { get; set; } = "sqlite-user-version-1";
    public string AssetAddressing { get; set; } = "sha256";
    public string RequiredMigration { get; set; } = "none";
}
