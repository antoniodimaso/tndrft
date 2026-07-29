using MERD.Domain;

namespace MERD.Application.Abstractions;

public interface IProjectRepository
{
    Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default);
    Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default);
}

public interface IAutosaveStore
{
    Task SaveAsync(MerdProject project, string? originalPath, CancellationToken cancellationToken = default);
    Task<AutosaveCandidate?> FindLatestAsync(CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default);
}

public sealed record AutosaveCandidate(
    string Path,
    string? OriginalPath,
    Guid DocumentId,
    DateTimeOffset SavedUtc);
