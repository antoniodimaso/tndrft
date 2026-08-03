using MERD.Application.Abstractions;
using MERD.Domain;

namespace MERD.Infrastructure.Storage;

public sealed class DocumentRecoveryService(
    IProjectRepository repository,
    IAppPaths paths,
    IErrorHandler? errors = null) : IDocumentRecoveryService
{
    private const string Extension = ".autosave.merd";

    public async Task SaveAsync(MerdProject project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        Directory.CreateDirectory(paths.RecoveryDirectory);
        await repository.SaveAsync(GetPath(project.Document.Id), project, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DocumentRecoverySnapshot?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(paths.RecoveryDirectory))
        {
            return null;
        }

        FileInfo[] candidates;
        try
        {
            candidates = Directory.EnumerateFiles(paths.RecoveryDirectory, $"*{Extension}", SearchOption.TopDirectoryOnly)
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Take(100)
                .ToArray();
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, "scan document recovery snapshots", notifyUser: false);
            return null;
        }
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var project = await repository.LoadAsync(candidate.FullName, cancellationToken).ConfigureAwait(false);
                return new DocumentRecoverySnapshot(project, candidate.LastWriteTimeUtc);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                errors?.Report(exception, $"load recovery snapshot '{candidate.Name}'", notifyUser: false);
            }
        }
        return null;
    }

    public Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeleteIfPresent(GetPath(documentId));
        DeleteIfPresent(GetPath(documentId) + ".bak");
        return Task.CompletedTask;
    }

    private string GetPath(Guid documentId)
        => Path.Combine(paths.RecoveryDirectory, $"{documentId:N}{Extension}");

    private static void DeleteIfPresent(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
