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

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IAppPaths
{
    string LogsDirectory { get; }
    string PluginsDirectory { get; }
}
