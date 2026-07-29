namespace MERD.Application.Abstractions;

public interface IFileDialogService
{
    string? OpenProject();
    string? SaveProject(string suggestedFileName);
    string? OpenImportFile();
    string? SavePdf(string suggestedFileName);
    string? SaveMarkdown(string suggestedFileName);
    string? OpenImage();
}

public interface IMessageService
{
    void ShowInfo(string message, string title = "MERD");
    void ShowError(string message, string title = "MERD");
    bool Confirm(string message, string title = "MERD");
    string? Prompt(string message, string initialValue = "", string title = "MERD");
    string? PromptMultiline(string message, string initialValue = "", string title = "MERD");
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IAppPaths
{
    string AutosaveDirectory { get; }
    string LogsDirectory { get; }
}
