using MERD.Domain;
using MERD.Domain.Validation;

namespace MERD.Infrastructure.Storage;

public sealed record MerdMigrationResult(
    string Path,
    bool AnalysisOnly,
    bool Succeeded,
    string? BackupPath,
    int QuarantinedContentCount,
    string? Error);

/// <summary>
/// Temporary one-way archive migrator. It is deliberately independent from the
/// desktop UI so it can be deleted together with the legacy readers after all
/// user archives have been verified and converted.
/// </summary>
public sealed class MerdArchiveMigrator(MerdPackageRepository? repository = null)
{
    private readonly MerdPackageRepository _repository = repository ?? new MerdPackageRepository();

    public async Task<MerdMigrationResult> AnalyzeAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var project = await _repository.LoadAsync(path, cancellationToken).ConfigureAwait(false);
            return Success(path, analysisOnly: true, project, backupPath: null);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Failure(path, analysisOnly: true, exception);
        }
    }

    public async Task<MerdMigrationResult> ConvertAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("The migration path has no parent directory.");
        var temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.migrating.tmp");
        var backupPath = fullPath + ".pre-v9.bak";

        try
        {
            var source = await _repository.LoadAsync(fullPath, cancellationToken).ConfigureAwait(false);
            await _repository.SaveAsync(temporaryPath, source, cancellationToken).ConfigureAwait(false);
            var converted = await _repository.LoadAsync(temporaryPath, cancellationToken).ConfigureAwait(false);
            VerifyEquivalent(source, converted);

            if (!File.Exists(backupPath))
            {
                File.Copy(fullPath, backupPath, overwrite: false);
                FlushFile(backupPath);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
            return Success(fullPath, analysisOnly: false, converted, backupPath);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Failure(fullPath, analysisOnly: false, exception);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static void VerifyEquivalent(MerdProject source, MerdProject converted)
    {
        var errors = DomainRules.Validate(converted);
        if (errors.Count != 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));

        if (source.Document.Id != converted.Document.Id
            || source.Document.Traverse().Select(node => node.Id)
                .SequenceEqual(converted.Document.Traverse().Select(node => node.Id)) is false
            || source.Assets.Keys.Order().SequenceEqual(converted.Assets.Keys.Order()) is false
            || source.Assets.Any(pair => !string.Equals(
                pair.Value.Sha256,
                converted.Assets[pair.Key].Sha256,
                StringComparison.OrdinalIgnoreCase))
            || source.Document.PluginQuarantine.Length != converted.Document.PluginQuarantine.Length)
        {
            throw new InvalidDataException("The converted archive is not semantically equivalent to its source.");
        }
    }

    private static void FlushFile(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.Read,
            1,
            FileOptions.WriteThrough);
        stream.Flush(flushToDisk: true);
    }

    private static MerdMigrationResult Success(
        string path,
        bool analysisOnly,
        MerdProject project,
        string? backupPath)
        => new(
            path,
            analysisOnly,
            true,
            backupPath,
            project.Document.PluginQuarantine.Length,
            null);

    private static MerdMigrationResult Failure(string path, bool analysisOnly, Exception exception)
        => new(path, analysisOnly, false, null, 0, exception.Message);
}
