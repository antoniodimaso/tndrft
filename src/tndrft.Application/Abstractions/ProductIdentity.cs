namespace tndrft.Application.Abstractions;

/// <summary>User-facing product identity supplied by the executable composition root.</summary>
public sealed record ProductIdentity
{
    public ProductIdentity(
        string displayName,
        string documentTypeLabel,
        string coreContributionLabel,
        string storageNamespace)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentTypeLabel);
        ArgumentException.ThrowIfNullOrWhiteSpace(coreContributionLabel);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageNamespace);
        if (Path.GetFileName(storageNamespace) != storageNamespace)
            throw new ArgumentException("The storage namespace must be one path segment.", nameof(storageNamespace));
        DisplayName = displayName;
        DocumentTypeLabel = documentTypeLabel;
        CoreContributionLabel = coreContributionLabel;
        StorageNamespace = storageNamespace;
    }

    public string DisplayName { get; }
    public string DocumentTypeLabel { get; }
    public string CoreContributionLabel { get; }
    public string StorageNamespace { get; }
}
