using MERD.Application.Abstractions;

namespace MERD.Avalonia.Editor;

/// <summary>Keeps background UI operations owned and observes every terminal failure.</summary>
internal sealed class EditorUiTaskRunner(Action<Exception, string, bool> report) : IDisposable
{
    private readonly HashSet<Task> _tasks = [];
    private bool _disposed;

    public void Run(Task task, string operation, bool notifyUser)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (_disposed) return;
        var observed = ObserveAsync(task, operation, notifyUser);
        lock (_tasks) _tasks.Add(observed);
        _ = observed.ContinueWith(
            completed =>
            {
                lock (_tasks) _tasks.Remove(completed);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task ObserveAsync(Task task, string operation, bool notifyUser)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded page work is expected during navigation and shutdown.
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            report(exception, operation, notifyUser);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_tasks) _tasks.Clear();
    }
}
