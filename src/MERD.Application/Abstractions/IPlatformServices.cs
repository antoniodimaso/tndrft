using MERD.Domain;

namespace MERD.Application.Abstractions;

public sealed record FileDialogFilter(string Name, IReadOnlyList<string> Extensions);

public interface IFileDialogService
{
    Task<string?> OpenFileAsync(
        string title,
        IReadOnlyList<FileDialogFilter> filters,
        CancellationToken cancellationToken = default);
    Task<string?> SaveFileAsync(
        string title,
        string suggestedFileName,
        string defaultExtension,
        IReadOnlyList<FileDialogFilter> filters,
        CancellationToken cancellationToken = default);
    Task<string?> OpenProjectAsync(CancellationToken cancellationToken = default);
    Task<string?> SaveProjectAsync(string suggestedFileName, CancellationToken cancellationToken = default);
    Task<string?> OpenImageAsync(CancellationToken cancellationToken = default);
    Task<string?> OpenPdfAsync(CancellationToken cancellationToken = default);
}

public enum UnsavedChangesChoice
{
    Cancel,
    Save,
    Discard
}

public interface IMessageService
{
    Task ShowInfoAsync(string message, string title = "MERD");
    Task ShowErrorAsync(string message, string title = "MERD");
    Task<bool> ConfirmAsync(string message, string title = "MERD");
    Task<UnsavedChangesChoice> AskSaveChangesAsync(string message = "Save changes before continuing?", string title = "MERD");
    Task<string?> PromptAsync(string message, string initialValue = "", string title = "MERD");
    Task<string?> PromptMultilineAsync(string message, string initialValue = "", string title = "MERD");
}

public interface IErrorHandler
{
    void Run(string operation, Action action, bool notifyUser = true);
    Task RunAsync(string operation, Func<Task> action, bool notifyUser = true);
    void Report(Exception exception, string operation, bool notifyUser = true);
    string LogsDirectory { get; }
}

public static class ExceptionPolicy
{
    public static bool IsFatal(Exception exception)
        => exception is OutOfMemoryException or StackOverflowException or AccessViolationException;

    public static bool IsOperational(Exception exception)
        => exception is IOException
            or InvalidDataException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or TimeoutException;

    public static bool CanContinueAfterUnhandled(Exception exception)
        => IsOperational(exception);
}

public interface IDiagnosticLog
{
    string LogsDirectory { get; }
    void Write(Exception exception, string operation);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}


public interface IApplicationDispatcher
{
    Task InvokeAsync(Action action, CancellationToken cancellationToken = default);
    Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken = default);
}

public interface IAppPaths
{
    string LogsDirectory { get; }
    string CacheDirectory { get; }
    string PluginsDirectory { get; }
    string PluginSettingsPath { get; }
    string RecoveryDirectory { get; }
    string WorkspacesDirectory => Path.Combine(RecoveryDirectory, "Workspaces");
}

/// <summary>Durable SQLite source of truth for an open document session.</summary>
public interface IProjectWorkspace
{
    string? WorkspaceDirectory { get; }
    void Open(string? sourcePath, MerdProject project, long revision);
    void Commit(MerdProject project, long revision);
    void Commit(MerdProject project, long revision, MERD.Application.Results.DocumentChangeSet changes)
        => Commit(project, revision);
    /// <summary>Loads one page by its stable document-node identifier when a lazy workspace supports it.</summary>
    MERD.Domain.Documents.PageContent? LoadPage(Guid pageNodeId) => null;
    void SetActivePage(Guid? pageNodeId);
    MerdProject? TryRecover(string sourcePath) => null;
    void MarkPackagePublished(string path, long revision) { }
}

public interface IDocumentStateCoordinator
{
    void Register(Func<CancellationToken, Task> flushParticipant);
    Task FlushAsync(CancellationToken cancellationToken = default);
}

public sealed record DocumentRecoverySnapshot(
    MerdProject Project,
    DateTimeOffset SavedUtc);

public interface IDocumentRecoveryService
{
    Task SaveAsync(MerdProject project, CancellationToken cancellationToken = default);
    Task<DocumentRecoverySnapshot?> GetLatestAsync(CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default);
}

public sealed record AssetFileContent(string FileName, string MediaType, byte[] Data);

public interface IAssetFileReader
{
    Task<AssetFileContent> ReadAsync(string path, CancellationToken cancellationToken = default);
}


public interface IDocumentExportArtifactProvider
{
    IReadOnlyList<string> GetAuxiliaryDirectoryPaths(string documentPath);
}


public interface IDocumentExportArtifactCleaner
{
    void CleanupObsoleteArtifacts(string documentPath, IReadOnlyList<string> committedDirectoryPaths);
}
