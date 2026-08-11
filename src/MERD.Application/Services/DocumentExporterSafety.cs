using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public static class DocumentExporterSafety
{
    public static Task ExportAtomicallyAsync(
        IDocumentExporter exporter,
        MerdProject project,
        string path,
        CancellationToken cancellationToken = default)
        => ExportAtomicallyCoreAsync(exporter, project, path, null, cancellationToken);

    public static Task ExportAtomicallyAsync(
        IDocumentExporter exporter,
        MerdProject project,
        string path,
        Action<Exception, string>? reportCleanupError,
        CancellationToken cancellationToken = default)
        => ExportAtomicallyCoreAsync(exporter, project, path, reportCleanupError, cancellationToken);

    private static async Task ExportAtomicallyCoreAsync(
        IDocumentExporter exporter,
        MerdProject project,
        string path,
        Action<Exception, string>? reportCleanupError,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("Invalid export path.");
        Directory.CreateDirectory(directory);
        var stagingDirectory = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        var temporaryPath = Path.Combine(stagingDirectory, Path.GetFileName(fullPath));
        string[] stagedDirectories = [];
        string[] targetDirectories = [];

        var validationErrors = DomainRules.Validate(project);
        if (validationErrors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
        }

        var backups = new List<(string Target, string Backup)>();
        var installedDirectories = new List<string>();
        try
        {
            Directory.CreateDirectory(stagingDirectory);
            await exporter.ExportAsync(project, temporaryPath, cancellationToken).ConfigureAwait(false);
            if (!File.Exists(temporaryPath))
            {
                throw new InvalidDataException("The exporter did not produce an output file.");
            }
            if (exporter is IDocumentExportArtifactProvider artifacts)
            {
                stagedDirectories = artifacts.GetAuxiliaryDirectoryPaths(temporaryPath)
                    .Select(Path.GetFullPath)
                    .ToArray();
                targetDirectories = stagedDirectories
                    .Select(staged => Path.Combine(directory, Path.GetFileName(staged)))
                    .ToArray();
            }
            ValidateArtifactPaths(stagedDirectories, targetDirectories, stagingDirectory, directory);
            InstallAuxiliaryDirectories(stagedDirectories, targetDirectories, backups, installedDirectories);
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        catch
        {
            RestoreAuxiliaryDirectories(backups, installedDirectories);
            throw;
        }
        finally
        {
            TryDeleteFile(temporaryPath, reportCleanupError);
            foreach (var staged in stagedDirectories) TryDeleteDirectory(staged, reportCleanupError);
            TryDeleteDirectory(stagingDirectory, reportCleanupError);
        }

        // Cleanup is intentionally best-effort after the new file and its sidecars are committed.
        foreach (var (_, backup) in backups) TryDeleteDirectory(backup, reportCleanupError);
        if (exporter is IDocumentExportArtifactCleaner cleaner)
        {
            try { cleaner.CleanupObsoleteArtifacts(fullPath, targetDirectories); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                reportCleanupError?.Invoke(exception, "clean obsolete export artifacts");
            }
        }
    }

    private static void ValidateArtifactPaths(
        string[] stagedDirectories,
        string[] targetDirectories,
        string stagingDirectory,
        string targetDirectory)
    {
        if (stagedDirectories.Length != targetDirectories.Length)
        {
            throw new InvalidDataException("The exporter returned an inconsistent auxiliary artifact set.");
        }
        if (stagedDirectories.Distinct(StringComparer.OrdinalIgnoreCase).Count() != stagedDirectories.Length
            || targetDirectories.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targetDirectories.Length)
        {
            throw new InvalidDataException("The exporter returned duplicate auxiliary artifacts.");
        }
        if (stagedDirectories.Any(path => !string.Equals(Path.GetDirectoryName(path), stagingDirectory, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Staged export artifacts must remain inside the staging directory.");
        }
        if (targetDirectories.Any(path => !string.Equals(Path.GetDirectoryName(path), targetDirectory, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Export auxiliary directories must remain beside the target document.");
        }
    }

    private static void InstallAuxiliaryDirectories(
        string[] stagedDirectories,
        string[] targetDirectories,
        List<(string Target, string Backup)> backups,
        List<string> installedDirectories)
    {
        for (var index = 0; index < targetDirectories.Length; index++)
        {
            var target = targetDirectories[index];
            if (Directory.Exists(target))
            {
                var backup = target + $".{Guid.NewGuid():N}.old";
                Directory.Move(target, backup);
                backups.Add((target, backup));
            }
            if (Directory.Exists(stagedDirectories[index]))
            {
                Directory.Move(stagedDirectories[index], target);
                installedDirectories.Add(target);
            }
        }
    }

    private static void RestoreAuxiliaryDirectories(
        List<(string Target, string Backup)> backups,
        List<string> installedDirectories)
    {
        foreach (var installed in installedDirectories.AsEnumerable().Reverse()) TryDeleteDirectory(installed);
        foreach (var (target, backup) in backups.AsEnumerable().Reverse())
        {
            if (Directory.Exists(backup) && !Directory.Exists(target)) Directory.Move(backup, target);
        }
    }

    private static void TryDeleteFile(string path, Action<Exception, string>? reportCleanupError = null)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            reportCleanupError?.Invoke(exception, "clean temporary export file");
        }
    }

    private static void TryDeleteDirectory(string path, Action<Exception, string>? reportCleanupError = null)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            reportCleanupError?.Invoke(exception, "clean temporary export directory");
        }
    }
}
