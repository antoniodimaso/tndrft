using tndrft.Domain;

namespace tndrft.Application.Abstractions;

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
    Task ShowInfoAsync(string message, string? title = null);
    Task ShowErrorAsync(string message, string? title = null);
    Task<bool> ConfirmAsync(string message, string? title = null);
    Task<UnsavedChangesChoice> AskSaveChangesAsync(string message = "Save changes before continuing?", string? title = null);
    Task<string?> PromptAsync(string message, string initialValue = "", string? title = null);
    Task<string?> PromptMultilineAsync(string message, string initialValue = "", string? title = null);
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
    Task InvokeAsync(Func<Task> action, CancellationToken cancellationToken = default);
    Task<T> InvokeAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default);
}

public interface IAppPaths
{
    string ApplicationDataDirectory { get; }
    string LogsDirectory => Path.Combine(ApplicationDataDirectory, "Logs");
    string CacheDirectory => Path.Combine(ApplicationDataDirectory, "Cache");
    string PluginsDirectory => Path.Combine(ApplicationDataDirectory, "Plugins");
    string PluginSettingsPath => Path.Combine(ApplicationDataDirectory, "plugin-settings.json");
    string UiSettingsPath => Path.Combine(ApplicationDataDirectory, "ui-settings.json");
    string ThemesDirectory => Path.Combine(ApplicationDataDirectory, "Themes");
    string WorkspaceLayoutPath => Path.Combine(ApplicationDataDirectory, "workspace-layout.json");
    string ToolbarLayoutPath => Path.Combine(ApplicationDataDirectory, "toolbar-layout.json");
    string WorkspacePageTabsPath => Path.Combine(ApplicationDataDirectory, "workspace-page-tabs.json");
    string RecoveryDirectory => Path.Combine(ApplicationDataDirectory, "Recovery");
    string WorkspacesDirectory => Path.Combine(RecoveryDirectory, "Workspaces");
}

/// <summary>Durable SQLite source of truth for an open document session.</summary>
public interface IProjectWorkspace
{
    string? WorkspaceDirectory { get; }
    Task OpenAsync(string? sourcePath, DocumentProject project, long revision, CancellationToken cancellationToken = default);
    Task CommitAsync(DocumentProject project, long revision, CancellationToken cancellationToken = default);
    Task CommitAsync(DocumentProject project, long revision, tndrft.Application.Results.DocumentChangeSet changes, CancellationToken cancellationToken = default)
        => CommitAsync(project, revision, cancellationToken);
    /// <summary>Loads one page by its stable document-node identifier when a lazy workspace supports it.</summary>
    Task<tndrft.Domain.Documents.PageContent?> LoadPageAsync(Guid pageNodeId, CancellationToken cancellationToken = default)
        => Task.FromResult<tndrft.Domain.Documents.PageContent?>(null);
    Task SetActivePageAsync(Guid? pageNodeId, CancellationToken cancellationToken = default);
    Task<DocumentProject?> TryRecoverAsync(string sourcePath, CancellationToken cancellationToken = default)
        => Task.FromResult<DocumentProject?>(null);
    Task MarkPackagePublishedAsync(string path, long revision, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}

public interface IDocumentStateCoordinator
{
    void Register(Func<CancellationToken, Task> flushParticipant);
    Task FlushAsync(CancellationToken cancellationToken = default);
}

public sealed record DocumentRecoverySnapshot(
    DocumentProject Project,
    DateTimeOffset SavedUtc);

public interface IDocumentRecoveryService
{
    Task SaveAsync(DocumentProject project, CancellationToken cancellationToken = default);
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
