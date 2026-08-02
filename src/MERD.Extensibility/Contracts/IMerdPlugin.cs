using MERD.Extensibility.Registry;

namespace MERD.Extensibility.Contracts;

public interface IMerdPlugin
{
    MerdPluginMetadata Metadata { get; }
    void Register(IMerdPluginRegistry registry);
}

public enum MerdPluginState
{
    Discovered,
    Registered,
    Active,
    Disabled,
    Failed
}

public sealed record MerdPluginStatus(
    MerdPluginMetadata Metadata,
    MerdPluginState State,
    string Origin,
    string? Diagnostic = null);
