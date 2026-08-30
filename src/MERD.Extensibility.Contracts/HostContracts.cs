namespace MERD.Extensibility.Contracts;

public enum PluginOrigin
{
    Native,
    External
}

public enum PluginState
{
    Discovered,
    Active,
    Disabled,
    Failed,
    Incompatible,
    Missing
}

public sealed record PluginStatus(
    PluginMetadata Metadata,
    PluginState State,
    PluginOrigin Origin,
    string PackagePath,
    IReadOnlyList<string> Capabilities,
    string? Diagnostic = null);

public interface IStateFlushParticipant
{
    Task FlushStateAsync(CancellationToken cancellationToken = default);
}

public interface IThemeParticipant
{
    void SetTheme(IReadOnlyDictionary<string, string> colors);
}
