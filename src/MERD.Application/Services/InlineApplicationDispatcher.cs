using MERD.Application.Abstractions;

namespace MERD.Application.Services;


public sealed class InlineApplicationDispatcher : IApplicationDispatcher
{
    public static InlineApplicationDispatcher Instance { get; } = new();

    private InlineApplicationDispatcher() { }

    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        action();
        return Task.CompletedTask;
    }

    public Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(action());
    }
}
