using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Validation;
using System.Collections.Immutable;

namespace MERD.Application.Services;

public static class DocumentExporterSafety
{
    private const int MaximumArtifactFiles = 10_000;
    private const long MaximumArtifactBytes = 512L * 1024L * 1024L;
    private const int ValidationBufferBytes = 64 * 1024;

    public sealed class ExportArtifactCleanupException : IOException
    {
        public ExportArtifactCleanupException(IReadOnlyList<Exception> failures)
            : base("The export completed, but one or more temporary artifacts could not be removed.",
                failures.Count == 1 ? failures[0] : new AggregateException(failures))
            => Failures = failures.ToImmutableArray();

        public ImmutableArray<Exception> Failures { get; }
    }

    public sealed class ExportTransactionException : IOException
    {
        public ExportTransactionException(Exception operationFailure, IReadOnlyList<Exception> cleanupFailures)
            : base("The export failed and cleanup also reported one or more failures.", operationFailure)
            => CleanupFailures = cleanupFailures.ToImmutableArray();

        public ImmutableArray<Exception> CleanupFailures { get; }
    }
    public static Task ExportAtomicallyAsync(
        IDocumentExporter exporter,
        DocumentProject project,
        string path,
        CancellationToken cancellationToken = default)
        => ExportAtomicallyCoreAsync(exporter, project, path, null, cancellationToken);

    public static Task ExportAtomicallyAsync(
        IDocumentExporter exporter,
        DocumentProject project,
        string path,
        Action<Exception, string>? reportCleanupError,
        CancellationToken cancellationToken = default)
        => ExportAtomicallyCoreAsync(exporter, project, path, reportCleanupError, cancellationToken);

    private static async Task ExportAtomicallyCoreAsync(
        IDocumentExporter exporter,
        DocumentProject project,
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
        var cleanupFailures = new List<(Exception Exception, string Operation)>();
        Exception? operationFailure = null;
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
            await ValidateStagedArtifactsAsync(
                temporaryPath, stagedDirectories, cancellationToken).ConfigureAwait(false);
            InstallAuxiliaryDirectories(stagedDirectories, targetDirectories, backups, installedDirectories);
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        catch (Exception exception)
        {
            operationFailure = exception;
            try
            {
                RestoreAuxiliaryDirectories(backups, installedDirectories);
            }
            catch (Exception rollbackException) when (ExceptionPolicy.IsOperational(rollbackException))
            {
                cleanupFailures.Add((rollbackException, "restore export artifacts"));
            }
        }
        finally
        {
            DeleteFileArtifact(temporaryPath, cleanupFailures);
            foreach (var staged in stagedDirectories) DeleteDirectoryArtifact(staged, cleanupFailures);
            DeleteDirectoryArtifact(stagingDirectory, cleanupFailures);
        }


        foreach (var (_, backup) in backups) DeleteDirectoryArtifact(backup, cleanupFailures);
        if (exporter is IDocumentExportArtifactCleaner cleaner)
        {
            try { cleaner.CleanupObsoleteArtifacts(fullPath, targetDirectories); }
            catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
            {
                cleanupFailures.Add((exception, "clean obsolete export artifacts"));
            }
        }
        if (cleanupFailures.Count != 0)
        {
            if (reportCleanupError is not null)
            {
                foreach (var failure in cleanupFailures)
                    reportCleanupError(failure.Exception, failure.Operation);
            }
            var failures = cleanupFailures.Select(failure => failure.Exception).ToArray();
            if (operationFailure is not null)
                throw new ExportTransactionException(operationFailure, failures);
            throw new ExportArtifactCleanupException(failures);
        }
        if (operationFailure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(operationFailure).Throw();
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
        foreach (var installed in installedDirectories.AsEnumerable().Reverse()) DeleteDirectoryArtifact(installed);
        foreach (var (target, backup) in backups.AsEnumerable().Reverse())
        {
            if (Directory.Exists(backup) && !Directory.Exists(target)) Directory.Move(backup, target);
        }
    }

    private static void DeleteFileArtifact(string path, List<(Exception Exception, string Operation)> failures)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            failures.Add((exception, "clean temporary export file"));
        }
    }

    private static async Task ValidateStagedArtifactsAsync(
        string documentPath,
        string[] stagedDirectories,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[ValidationBufferBytes];
        await ValidateRegularFileAsync(documentPath, buffer, cancellationToken).ConfigureAwait(false);
        var files = 0;
        long totalBytes = 0;
        foreach (var directory in stagedDirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(directory))
                throw new InvalidDataException("An auxiliary export directory is a regular file.");
            if (!Directory.Exists(directory)) continue;
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Auxiliary export directories cannot be symbolic links.");

            var pending = new Stack<(string Path, int Depth)>();
            pending.Push((directory, 0));
            while (pending.TryPop(out var current))
            {
                if (current.Depth > 128)
                    throw new InvalidDataException("The auxiliary export directory nesting is too deep.");
                foreach (var artifact in Directory.EnumerateFileSystemEntries(current.Path))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var attributes = File.GetAttributes(artifact);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Auxiliary export artifacts cannot contain symbolic links.");
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        pending.Push((artifact, current.Depth + 1));
                        continue;
                    }
                    if (++files > MaximumArtifactFiles)
                        throw new InvalidDataException("The export contains too many auxiliary files.");
                    var length = new FileInfo(artifact).Length;
                    try { totalBytes = checked(totalBytes + length); }
                    catch (OverflowException exception)
                    {
                        throw new InvalidDataException("The auxiliary export size overflows.", exception);
                    }
                    if (totalBytes > MaximumArtifactBytes)
                        throw new InvalidDataException("The auxiliary export exceeds the 512 MiB safety limit.");
                    await ValidateRegularFileAsync(artifact, buffer, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task ValidateRegularFileAsync(
        string path,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("An export artifact is not a regular file.");
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read,
            ValidationBufferBytes,
            FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.WriteThrough);
        while (await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) != 0)
        {
        }
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static void DeleteDirectoryArtifact(
        string path,
        List<(Exception Exception, string Operation)>? failures = null)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            if (failures is null) throw new ExportArtifactCleanupException([exception]);
            failures.Add((exception, "clean temporary export directory"));
        }
    }
}
