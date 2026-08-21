namespace MERD.Extensibility.Contracts;

public enum MerdContributionOwnerKind { Core, Plugin }

public sealed record MerdContributionOwner(
    string Id,
    string DisplayName,
    MerdContributionOwnerKind Kind)
{
    public static MerdContributionOwner Core { get; } = new("merd.core", "MERD core", MerdContributionOwnerKind.Core);

    public bool IsCore => Kind == MerdContributionOwnerKind.Core;

    public static MerdContributionOwner FromPlugin(MerdPluginMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return new(metadata.Id, metadata.Name, MerdContributionOwnerKind.Plugin);
    }
}
