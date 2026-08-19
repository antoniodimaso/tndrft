namespace MERD.Extensibility.Contracts;

public enum MerdPluginOrigin
{
    Native,
    External
}

public enum MerdPluginState
{
    Discovered,
    Active,
    Disabled,
    Failed,
    Incompatible,
    Missing
}

public sealed record MerdPluginStatus(
    MerdPluginMetadata Metadata,
    MerdPluginState State,
    MerdPluginOrigin Origin,
    string PackagePath,
    IReadOnlyList<string> Capabilities,
    string? Diagnostic = null);

public interface IMerdStateFlushParticipant
{
    Task FlushStateAsync(CancellationToken cancellationToken = default);
}

public interface IMerdThemeParticipant
{
    void SetTheme(IReadOnlyDictionary<string, string> colors);
}
