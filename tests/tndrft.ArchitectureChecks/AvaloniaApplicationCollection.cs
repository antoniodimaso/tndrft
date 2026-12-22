using System.Diagnostics;
using Avalonia.Threading;
using Xunit;

namespace tndrft.ArchitectureChecks;

[CollectionDefinition("Avalonia application", DisableParallelization = true)]
public sealed class AvaloniaApplicationTestGroup
{
    internal static Task RunOnDispatcherAsync(Func<Task> test)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(DispatcherPriority.Normal));
        try
        {
            var task = test();
            var time = Stopwatch.StartNew();
            while (!task.IsCompleted)
            {
                dispatcher.RunJobs();
                if (time.Elapsed > TimeSpan.FromSeconds(15))
                    throw new TimeoutException("The Avalonia test did not complete on its dispatcher.");
                Thread.Sleep(1);
            }
            return task;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }
}
