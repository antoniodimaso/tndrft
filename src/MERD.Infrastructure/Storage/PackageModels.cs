namespace MERD.Infrastructure.Storage;

internal sealed class ProjectPackageManifest
{
    public string Format { get; set; } = PersistenceFormatV10.Identifier;
    public int Version { get; set; } = PersistenceFormatV10.Version;
    public DateTimeOffset SavedUtc { get; set; }
    public ProjectDocumentEntry Document { get; set; } = new();
    public List<ProjectPackageAssetEntry> Assets { get; set; } = [];
    public List<ProjectPackagePluginRequirementEntry> Plugins { get; set; } = [];
}

internal sealed class ProjectDocumentEntry
{
    public string Entry { get; set; } = "document.json";
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
}

internal sealed class ProjectPackageAssetEntry
{
    public Guid Id { get; set; }
    public string Entry { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string MediaType { get; set; } = "application/octet-stream";
    public string Sha256 { get; set; } = string.Empty;
    public long Length { get; set; }
}

internal sealed class ProjectPackagePluginRequirementEntry
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public string Scope { get; set; } = string.Empty;
}
