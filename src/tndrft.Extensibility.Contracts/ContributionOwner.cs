namespace tndrft.Extensibility.Contracts;

public enum ContributionOwnerKind { Core, Plugin }

public sealed record ContributionOwner(
    string Id,
    string DisplayName,
    ContributionOwnerKind Kind)
{
    public static ContributionOwner Core { get; } = new("tndrft.core", "tndrft core", ContributionOwnerKind.Core);

    public bool IsCore => Kind == ContributionOwnerKind.Core;

    public static ContributionOwner FromPlugin(PluginMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return new(metadata.Id, metadata.Name, ContributionOwnerKind.Plugin);
    }
}
