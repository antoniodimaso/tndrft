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
    private readonly Func<bool> _isBusy;
    private readonly DispatcherTimer _timer;
    private bool _saving;
    private bool _disposed;

    public DesktopDocumentRecoveryCoordinator(
        DocumentSession session,
        IDocumentStateCoordinator stateCoordinator,
        IDocumentRecoveryService recovery,
        IMessageService messages,
        IErrorHandler errors,
        Func<bool> isBusy)
    {
        _session = session;
        _stateCoordinator = stateCoordinator;
        _recovery = recovery;
        _messages = messages;
        _errors = errors;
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
            $"MERD found an autosaved copy of '{snapshot.Project.Document.Title}' from {snapshot.SavedUtc.ToLocalTime():g}. Restore it?",
            "Recover document").ConfigureAwait(true);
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
        if (_saving || !_session.IsDirty || _isBusy())
        {
            return;
        }

        _saving = true;
        try
        {
            await _stateCoordinator.FlushAsync().ConfigureAwait(true);
            _session.CaptureCurrentPageForSave();
            DocumentAssetReferences.RemoveUnreferenced(_session.Project);
            await _recovery.SaveAsync(_session.Project).ConfigureAwait(true);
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
