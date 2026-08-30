namespace MERD.Extensibility.Contracts;

public sealed record PluginCatalogEntry(
    PluginMetadata Metadata,
    PluginOrigin Origin,
    PluginState State,
    bool EnabledForCurrentRun,
    bool ConfiguredEnabled,
    IReadOnlyList<string> Capabilities,
    string PackagePath,
    string? Diagnostic = null)
{
    public bool RestartRequired => EnabledForCurrentRun != ConfiguredEnabled;
    public int LoadOrder { get; init; }
}

public interface IPluginCatalog : IDisposable
{
    IReadOnlyList<PluginCatalogEntry> Entries { get; }
    Task SetEnabledAsync(string pluginId, bool enabled, CancellationToken cancellationToken = default);
    Task SetLoadOrderAsync(IReadOnlyList<string> orderedPluginIds, CancellationToken cancellationToken = default);
}

public sealed class PluginSettings
{
    public int Version { get; set; } = 2;
    public Dictionary<string, bool> Enabled { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> TrustedPackageHashes { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, string?>> Values { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> LoadOrder { get; set; } = new(StringComparer.Ordinal);
}

public interface IPluginSettingsStore
{
    Task<PluginSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(PluginSettings settings, CancellationToken cancellationToken = default);
}

public interface IPluginValueSettingsStore
{
    Task<string?> GetValueAsync(string pluginId, string key, CancellationToken cancellationToken = default);
    Task SetValueAsync(string pluginId, string key, string? value, CancellationToken cancellationToken = default);
}
