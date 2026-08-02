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
    Task<UnsavedChangesChoice> AskSaveChangesAsync(string message = "Do you want to save your changes?", string title = "MERD");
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
    public static bool IsRecoverable(Exception exception)
        => exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException;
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

public interface IAppPaths
{
    string LogsDirectory { get; }
    string PluginsDirectory { get; }
    string PluginSettingsPath { get; }
    string RecoveryDirectory { get; }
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

/// <summary>Declares sidecar directories produced together with an exported document.</summary>
public interface IDocumentExportArtifactProvider
{
    IReadOnlyList<string> GetAuxiliaryDirectoryPaths(string documentPath);
}
