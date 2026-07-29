using System.IO;
using System.Text;
using System.Windows;
using MERD.Application.Abstractions;

namespace MERD.Wpf.Services;

public sealed class ApplicationErrorHandler : IErrorHandler
{
    private readonly IMessageService _messages;
    private readonly object _logLock = new();

    public ApplicationErrorHandler(IAppPaths paths, IMessageService messages)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(messages);
        _messages = messages;
        LogsDirectory = paths.LogsDirectory;
    }

    public string LogsDirectory { get; }

    public void Run(string operation, Action action, bool notifyUser = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            // User cancellation is not an application error.
        }
        catch (Exception exception) when (!IsFatal(exception))
        {
            Report(exception, operation, notifyUser);
        }
    }

    public async Task RunAsync(string operation, Func<Task> action, bool notifyUser = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            await action().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // User cancellation is not an application error.
        }
        catch (Exception exception) when (!IsFatal(exception))
        {
            Report(exception, operation, notifyUser);
        }
    }

    public void Report(Exception exception, string operation, bool notifyUser = true)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var logPath = TryWriteLog(exception, operation);

        if (!notifyUser)
        {
            return;
        }

        var message = new StringBuilder()
            .AppendLine($"MERD could not complete: {operation}.")
            .AppendLine()
            .AppendLine(GetFriendlyMessage(exception));

        if (logPath is not null)
        {
            message.AppendLine().AppendLine("A technical log was written to:").Append(logPath);
        }

        ShowNotification(message.ToString());
    }

    private void ShowNotification(string message)
    {
        void ShowCore()
        {
            try
            {
                _messages.ShowError(message, "MERD — operation failed");
            }
            catch
            {
                try
                {
                    MessageBox.Show(
                        message,
                        "MERD — operation failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                catch
                {
                    // Error reporting must never trigger another application failure.
                }
            }
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            _ = dispatcher.BeginInvoke((Action)ShowCore);
            return;
        }

        ShowCore();
    }

    private string? TryWriteLog(Exception exception, string operation)
    {
        try
        {
            lock (_logLock)
            {
                Directory.CreateDirectory(LogsDirectory);
                var timestamp = DateTimeOffset.Now;
                var path = Path.Combine(LogsDirectory, $"merd-{timestamp:yyyyMMdd}.log");
                var entry = new StringBuilder()
                    .AppendLine(new string('=', 80))
                    .AppendLine($"Timestamp: {timestamp:O}")
                    .AppendLine($"Operation: {operation}")
                    .AppendLine($"MERD version: {typeof(ApplicationErrorHandler).Assembly.GetName().Version}")
                    .AppendLine($"OS: {Environment.OSVersion}")
                    .AppendLine($"Runtime: {Environment.Version}")
                    .AppendLine()
                    .AppendLine(exception.ToString())
                    .AppendLine()
                    .ToString();

                File.AppendAllText(path, entry, Encoding.UTF8);
                return path;
            }
        }
        catch
        {
            return null;
        }
    }

    private static bool IsFatal(Exception exception)
        => exception is OutOfMemoryException or StackOverflowException or AccessViolationException;

    private static string GetFriendlyMessage(Exception exception)
    {
        var source = exception;
        while (source.InnerException is not null)
        {
            source = source.InnerException;
        }

        return string.IsNullOrWhiteSpace(source.Message)
            ? "An unexpected error occurred. The application will remain open when recovery is possible."
            : source.Message;
    }
}
