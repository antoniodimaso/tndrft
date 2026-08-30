namespace MERD.Application.Abstractions;

/// <summary>User-facing product identity supplied by the executable composition root.</summary>
public sealed record ProductIdentity
{
    public ProductIdentity(
        string displayName,
        string documentTypeLabel,
        string coreContributionLabel,
        string resourceAssemblyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentTypeLabel);
        ArgumentException.ThrowIfNullOrWhiteSpace(coreContributionLabel);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceAssemblyName);
        DisplayName = displayName;
        DocumentTypeLabel = documentTypeLabel;
        CoreContributionLabel = coreContributionLabel;
        ResourceAssemblyName = resourceAssemblyName;
    }

    public string DisplayName { get; }
    public string DocumentTypeLabel { get; }
    public string CoreContributionLabel { get; }
    public string ResourceAssemblyName { get; }
}
