using MERD.Domain;

namespace MERD.Application.Abstractions;

public interface IProjectRepository
{
    Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default);
    Task<ProjectSaveResult> SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default);
}

public sealed record ProjectSaveResult(MerdProject Project);
