using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Validation;

namespace tndrft.Infrastructure.Storage;

/// <summary>Reads and publishes Typendraft document packages.</summary>
public sealed class ProjectPackageRepository : IProjectRepository
{
    public Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        return AppendOnlyProjectContainer.LoadAsync(Path.GetFullPath(path), cancellationToken);
    }

    public async Task<ProjectSaveResult> SaveAsync(
        string path,
        DocumentProject project,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);
        var errors = DomainRules.Validate(project);
        if (errors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Invalid save path.");
        Directory.CreateDirectory(directory);

        if (File.Exists(fullPath))
        {
            if (!AppendOnlyProjectContainer.HasPackageHeader(fullPath))
                throw new InvalidDataException("The destination is not a supported Typendraft document.");
            await AppendOnlyProjectContainer.AppendAsync(fullPath, project, revision: 0, cancellationToken).ConfigureAwait(false);
            if (await AppendOnlyProjectContainer.NeedsCompactionAsync(fullPath, cancellationToken).ConfigureAwait(false))
            {
                var temporaryCompaction = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.compact.tmp");
                try
                {
                    await AppendOnlyProjectContainer.CompactAsync(temporaryCompaction, project, revision: 0, cancellationToken).ConfigureAwait(false);
                    File.Replace(temporaryCompaction, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                finally { DeleteArtifact(temporaryCompaction); }
            }
            return new ProjectSaveResult(await AppendOnlyProjectContainer.RebindAssetsAsync(fullPath, project, cancellationToken).ConfigureAwait(false));
        }

        var temporaryPackage = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await AppendOnlyProjectContainer.SaveAsync(temporaryPackage, project, revision: 0, cancellationToken).ConfigureAwait(false);
            await AppendOnlyProjectContainer.ValidateAsync(temporaryPackage, project, cancellationToken).ConfigureAwait(false);
            await FlushToDiskAsync(temporaryPackage, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPackage, fullPath);
            return new ProjectSaveResult(await AppendOnlyProjectContainer.RebindAssetsAsync(fullPath, project, cancellationToken).ConfigureAwait(false));
        }
        finally { DeleteArtifact(temporaryPackage); }
    }

    public static async Task CompactAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!AppendOnlyProjectContainer.HasPackageHeader(fullPath))
            throw new InvalidDataException("Only Typendraft document packages can be compacted.");
        var project = await AppendOnlyProjectContainer.LoadAsync(fullPath, cancellationToken).ConfigureAwait(false);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Invalid package path.");
        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.compact.tmp");
        try
        {
            await AppendOnlyProjectContainer.CompactAsync(temporary, project, revision: 0, cancellationToken).ConfigureAwait(false);
            File.Replace(temporary, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        finally { DeleteArtifact(temporary); }
    }

    private static async Task FlushToDiskAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static void DeleteArtifact(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ArtifactCleanupException(path, exception);
        }
    }
}
