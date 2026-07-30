using System.Globalization;
using System.Text;
using Avalonia.Threading;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Services;

public sealed class ApplicationErrorHandler(IMessageService messages, IAppPaths paths) : IErrorHandler
{
    public string LogsDirectory => DiagnosticLogPaths.GetVersionDirectory(paths.LogsDirectory);

    public void Run(string operation, Action action, bool notifyUser = true)
    {
        try { action(); }
        catch (Exception exception) when (IsRecoverable(exception)) { Report(exception, operation, notifyUser); }
    }

    public async Task RunAsync(string operation, Func<Task> action, bool notifyUser = true)
    {
        try { await action(); }
        catch (Exception exception) when (IsRecoverable(exception)) { Report(exception, operation, notifyUser); }
    }

    public void Report(Exception exception, string operation, bool notifyUser = true)
    {
        try
        {
            Directory.CreateDirectory(LogsDirectory);
            var path = Path.Combine(LogsDirectory, $"merd-{DateTimeOffset.Now:yyyyMMdd}.log");
            var timestamp = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture);
            var entry = new StringBuilder()
                .AppendLine(new string('-', 80))
                .AppendLine("Time: " + timestamp)
                .AppendLine("MERD version: " + DiagnosticLogPaths.ApplicationVersion)
                .AppendLine("OS: " + Environment.OSVersion)
                .AppendLine("Runtime: " + Environment.Version)
                .AppendLine("Operation: " + operation)
                .AppendLine(exception.ToString())
                .ToString();
            File.AppendAllText(path, entry);
        }
        catch
        {
            // Logging must never hide the original problem or terminate the application.
        }

        if (!notifyUser) return;
        var text = $"MERD could not {operation}.\n\n{exception.Message}\n\nA diagnostic log was written to:\n{LogsDirectory}";
        Dispatcher.UIThread.Post(() => _ = messages.ShowErrorAsync(text));
    }

    public static bool IsRecoverable(Exception exception)
        => exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException;
}
