using Avalonia.Threading;
using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Services;

public sealed class ApplicationErrorHandler(IMessageService messages, IDiagnosticLog diagnosticLog) : IErrorHandler
{
    private readonly object _notificationGate = new();
    private Task _notificationTail = Task.CompletedTask;

    public string LogsDirectory => diagnosticLog.LogsDirectory;

    public void Run(string operation, Action action, bool notifyUser = true)
    {
        try { action(); }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            Report(exception, operation, notifyUser);
        }
        catch (Exception exception) when (!ExceptionPolicy.IsFatal(exception))
        {
            Report(exception, operation, notifyUser);
            throw;
        }
    }

    public async Task RunAsync(string operation, Func<Task> action, bool notifyUser = true)
    {
        try { await action(); }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            Report(exception, operation, notifyUser);
        }
        catch (Exception exception) when (!ExceptionPolicy.IsFatal(exception))
        {
            Report(exception, operation, notifyUser);
            throw;
        }
    }

    public void Report(Exception exception, string operation, bool notifyUser = true)
    {
        diagnosticLog.Write(exception, operation);

        if (!notifyUser) return;
        var text = $"Could not {operation}.\n\nDiagnostic log:\n{LogsDirectory}";
        Dispatcher.UIThread.Post(() =>
        {
            lock (_notificationGate)
            {
                _notificationTail = ShowNotificationAfterAsync(_notificationTail, text);
            }
        });
    }

    private async Task ShowNotificationAfterAsync(Task predecessor, string text)
    {
        try
        {
            await predecessor;
            await messages.ShowErrorAsync(text);
        }
        catch (Exception exception) when (!ExceptionPolicy.IsFatal(exception))
        {
            diagnosticLog.Write(exception, "show an error notification");
        }
    }
}
