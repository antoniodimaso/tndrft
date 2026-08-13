using MERD.Application.Abstractions;

namespace MERD.Avalonia.PluginAdapters;

/// <summary>Owns asynchronous UI work until completion and reports every recoverable failure.</summary>
internal sealed class UiTaskRunner(IErrorHandler errors) : IDisposable
{
    private readonly HashSet<Task> _tasks = [];
    private bool _disposed;

    public void Run(Task task, string operation)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (_disposed) return;

        var observed = ObserveAsync(task, operation);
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

    private async Task ObserveAsync(Task task, string operation)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A newer view/document operation superseded this work.
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors.Report(exception, operation);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_tasks) _tasks.Clear();
    }
}
