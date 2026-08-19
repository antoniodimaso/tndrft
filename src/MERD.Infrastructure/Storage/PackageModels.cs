namespace MERD.Infrastructure.Storage;

internal sealed class MerdManifest
{
    public string Format { get; set; } = PersistenceFormatV10.Identifier;
    public int Version { get; set; } = PersistenceFormatV10.Version;
    public DateTimeOffset SavedUtc { get; set; }
    public MerdDocumentEntry Document { get; set; } = new();
    public List<MerdAssetEntry> Assets { get; set; } = [];
    public List<MerdPluginRequirementEntry> Plugins { get; set; } = [];
}

internal sealed class MerdDocumentEntry
{
    public string Entry { get; set; } = MerdPackageRepository.DocumentEntryName;
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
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
    public string Scope { get; set; } = string.Empty;
}
