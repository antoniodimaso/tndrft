using MERD.Domain;

namespace MERD.Application.Abstractions;

public interface IProjectRepository
{
    Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default);
    Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default);
}
