using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Domain.Documents;

namespace MERD.Avalonia.Services;

public sealed class DesktopDocumentRecoveryCoordinator : IDisposable
{
    private readonly DocumentSession _session;
    private readonly IDocumentStateCoordinator _stateCoordinator;
    private readonly IDocumentRecoveryService _recovery;
    private readonly IMessageService _messages;
    private readonly IErrorHandler _errors;
    private readonly DocumentOperationGate _operations;
    private readonly Func<bool> _isBusy;
    private readonly DispatcherTimer _timer;
    private bool _saving;
    private long _lastRecoveryChangeVersion = -1;
    private bool _disposed;

    public DesktopDocumentRecoveryCoordinator(
        DocumentSession session,
        IDocumentStateCoordinator stateCoordinator,
        IDocumentRecoveryService recovery,
        IMessageService messages,
        IErrorHandler errors,
        DocumentOperationGate operations,
        Func<bool> isBusy)
    {
        _session = session;
        _stateCoordinator = stateCoordinator;
        _recovery = recovery;
        _messages = messages;
        _errors = errors;
        _operations = operations;
        _isBusy = isBusy;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += OnTimerTick;
    }

    public void Start() => _timer.Start();

    public async Task OfferLatestRecoveryAsync()
    {
        var snapshot = await _recovery.GetLatestAsync().ConfigureAwait(true);
        if (snapshot is null)
        {
            return;
        }

        var restore = await _messages.ConfirmAsync(
            $"Restore the autosave of '{snapshot.Project.Document.Title}' from {snapshot.SavedUtc.ToLocalTime():g}?",
            "Recovery").ConfigureAwait(true);
        if (restore)
        {
            _session.Replace(snapshot.Project, path: null, isDirty: true);
        }
        else
        {
            await _recovery.DeleteAsync(snapshot.Project.Document.Id).ConfigureAwait(true);
        }
    }

    private async void OnTimerTick(object? sender, EventArgs e)
    {
        if (_saving || !_session.IsDirty || _isBusy()
            || _session.ChangeVersion == _lastRecoveryChangeVersion)
        {
            return;
        }

        _saving = true;
        try
        {
            await _operations.RunAsync(async token =>
            {
                await _stateCoordinator.FlushAsync(token).ConfigureAwait(true);
                var recoveryChangeVersion = _session.ChangeVersion;
                if (recoveryChangeVersion == _lastRecoveryChangeVersion) return;
                var snapshot = ProjectSnapshot.Create(_session.Snapshot.Project);
                _session.CaptureCurrentPageForSave(snapshot);
                DocumentAssetReferences.RemoveUnreferenced(snapshot);
                await _recovery.SaveAsync(snapshot, token).ConfigureAwait(true);
                _lastRecoveryChangeVersion = recoveryChangeVersion;
            }).ConfigureAwait(true);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            _errors.Report(exception, "autosave document recovery snapshot", notifyUser: false);
        }
        finally
        {
            _saving = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        GC.SuppressFinalize(this);
    }
}
