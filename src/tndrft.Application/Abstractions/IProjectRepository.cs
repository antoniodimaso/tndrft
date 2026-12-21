using tndrft.Domain;
using tndrft.Kernel;

namespace tndrft.Application.Abstractions;

public interface IProjectRepository
{
    Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default);
    Task<ProjectSaveResult> SaveAsync(string path, DocumentProject project, CancellationToken cancellationToken = default);
}

public sealed record ProjectSaveResult(DocumentProject Project);

public interface IPluginSearchTextProvider
{
    string? GetBlockText(string pluginId, string typeId, int schemaVersion, PluginPayload payload);
    string? GetInlineText(string pluginId, string typeId, int schemaVersion, PluginPayload payload);
}

public enum PackagePublicationStatus
{
    WorkingCopySaved,
    Updating,
    Updated,
    NotUpdated,
    Error
}

public interface IProjectPackagePublisher
{
    event EventHandler<PackagePublicationStatusChangedEventArgs>? StatusChanged;
    Task<ProjectSaveResult> PublishAsync(
        string path,
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken = default);
    Task WaitForIdleAsync(CancellationToken cancellationToken = default);
}

public sealed class PackagePublicationStatusChangedEventArgs(
    PackagePublicationStatus status,
    long revision,
    Exception? error = null) : EventArgs
{
    public PackagePublicationStatus Status { get; } = status;
    public long Revision { get; } = revision;
    public Exception? Error { get; } = error;
}
