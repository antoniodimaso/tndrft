using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Contracts;

/// <summary>Registers declarative contributions exposed by a plug-in package.</summary>
public interface IMerdContributionProvider
{
    void RegisterContributions(IMerdPluginRegistry registry);
}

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
