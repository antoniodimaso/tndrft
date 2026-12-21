using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Services;

public sealed class DocumentStateCoordinator : IDocumentStateCoordinator, IDisposable
{
    private readonly List<Func<CancellationToken, Task>> _participants = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public void Register(Func<CancellationToken, Task> flushParticipant)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(flushParticipant);
        if (!_participants.Contains(flushParticipant))
        {
            _participants.Add(flushParticipant);
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            foreach (var participant in _participants.ToArray())
            {
                cancellationToken.ThrowIfCancellationRequested();
                await participant(cancellationToken).ConfigureAwait(true);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _participants.Clear();
        _gate.Dispose();
        GC.SuppressFinalize(this);
    }
}
