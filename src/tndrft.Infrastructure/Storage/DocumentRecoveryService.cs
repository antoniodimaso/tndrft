using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Infrastructure.Platform;

namespace tndrft.Infrastructure.Storage;

public sealed class DocumentRecoveryService(
    IProjectRepository repository,
    IAppPaths paths,
    IErrorHandler? errors = null,
    IClock? clock = null) : IDocumentRecoveryService
{
    private const string Extension = ".autosave" + DocumentFileFormat.Extension;
    private const int MaximumRecoveryFiles = 50;
    private const long MaximumRecoveryBytes = 1024L * 1024L * 1024L;
    private readonly IClock _clock = clock ?? new SystemClock();

    public async Task SaveAsync(DocumentProject project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        Directory.CreateDirectory(paths.RecoveryDirectory);
        var activePath = GetPath(project.Document.Id);
        await repository.SaveAsync(activePath, project, cancellationToken).ConfigureAwait(false);
        Prune(activePath);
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
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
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
            catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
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

    private void Prune(string? activePath = null)
    {
        try
        {
            if (!Directory.Exists(paths.RecoveryDirectory)) return;
            var active = activePath is null ? null : Path.GetFullPath(activePath);
            var files = Directory.EnumerateFiles(paths.RecoveryDirectory, $"*{Extension}", SearchOption.TopDirectoryOnly)
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ToList();
            var total = files.Sum(file => file.Length);
            var cutoff = _clock.UtcNow.UtcDateTime.AddDays(-30);
            for (var index = 0; index < files.Count; index++)
            {
                var file = files[index];
                if (active is not null && string.Equals(file.FullName, active, PathComparison)) continue;
                if (file.LastWriteTimeUtc < cutoff || index >= MaximumRecoveryFiles || total > MaximumRecoveryBytes)
                {
                    total -= file.Length;
                    file.Delete();
                }
            }
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            errors?.Report(exception, "prune document recovery snapshots", notifyUser: false);
        }
    }

    private static StringComparison PathComparison
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
