using MERD.Plugin.SDK;

namespace MERD.Avalonia.PluginAdapters.PluginAdapters;

/// <summary>Coalesces small panel-state writes and exposes an explicit drain point.</summary>
internal sealed class PluginPanelStateWriter
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(150);
    private readonly IPluginSettingsCapability _settings;
    private readonly IPluginLogger _logger;
    private readonly string _key;
    private readonly CancellationToken _shutdownToken;
    private readonly object _gate = new();
    private string? _pending;
    private Task? _worker;
    private TaskCompletionSource<bool>? _wake;
    private bool _flushRequested;

    public PluginPanelStateWriter(
        IPluginSettingsCapability settings,
        IPluginLogger logger,
        string key,
        CancellationToken shutdownToken)
    {
        _settings = settings;
        _logger = logger;
        _key = key;
        _shutdownToken = shutdownToken;
    }

    public void Schedule(string value)
    {
        lock (_gate)
        {
            _pending = value;
            _wake?.TrySetResult(true);
            _worker ??= WritePendingAsync();
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        Task? worker;
        lock (_gate)
        {
            _flushRequested = true;
            _wake?.TrySetResult(true);
            worker = _worker;
            if (_pending is not null && worker is null)
            {
                worker = _worker = WritePendingAsync();
            }
        }

        if (worker is not null)
        {
            await worker.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WritePendingAsync()
    {
        while (true)
        {
            TaskCompletionSource<bool>? wake;
            bool flushImmediately;
            lock (_gate)
            {
                if (_pending is null)
                {
                    _worker = null;
                    _wake = null;
                    _flushRequested = false;
                    return;
                }

                flushImmediately = _flushRequested;
                wake = _wake ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            if (!flushImmediately)
            {
                try
                {
                    await Task.WhenAny(Task.Delay(Debounce, _shutdownToken), wake.Task)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Shutdown cancellation is handled by the settings write below.
                }
            }

            string value;
            lock (_gate)
            {
                value = _pending!;
                _pending = null;
                _wake = null;
                _flushRequested = false;
            }

            try
            {
                await _settings.SetAsync(_key, value, _shutdownToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_shutdownToken.IsCancellationRequested)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                // The host may dispose the settings store immediately after the
                // final state flush during shutdown. There is no work left to retry.
                return;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, $"save plug-in panel state '{_key}'");
            }
        }
    }
}
