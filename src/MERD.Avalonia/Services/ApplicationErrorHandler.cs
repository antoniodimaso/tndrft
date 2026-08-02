using Avalonia.Threading;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Services;

public sealed class ApplicationErrorHandler(IMessageService messages, IDiagnosticLog diagnosticLog) : IErrorHandler
{
    public string LogsDirectory => diagnosticLog.LogsDirectory;

    public void Run(string operation, Action action, bool notifyUser = true)
    {
        try { action(); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception)) { Report(exception, operation, notifyUser); }
    }

    public async Task RunAsync(string operation, Func<Task> action, bool notifyUser = true)
    {
        try { await action(); }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception)) { Report(exception, operation, notifyUser); }
    }

    public void Report(Exception exception, string operation, bool notifyUser = true)
    {
        diagnosticLog.Write(exception, operation);

        if (!notifyUser) return;
        var text = $"MERD could not {operation}.\n\n{exception.Message}\n\nA diagnostic log was written to:\n{LogsDirectory}";
        Dispatcher.UIThread.Post(() => _ = messages.ShowErrorAsync(text));
    }
}
