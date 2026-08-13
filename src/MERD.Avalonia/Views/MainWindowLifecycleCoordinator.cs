using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Domain.Documents;
using MERD.Extensibility.Loading;
using MERD.Presentation.ViewModels;

namespace MERD.Avalonia.Views;

/// <summary>Coordinates fatal recovery and the asynchronous application shutdown boundary.</summary>
internal sealed class MainWindowLifecycleCoordinator(
    DocumentSession session,
    IDocumentRecoveryService recovery,
    IErrorHandler errors,
    IDocumentStateCoordinator stateCoordinator,
    MainWindowViewModel viewModel,
    Action preparePanelsForClose,
    MerdPluginLoader pluginRuntime)
{
    private bool _closeAllowed;
    private bool _closeInProgress;

    public bool CloseAllowed => _closeAllowed;

    public bool HandleUnhandledException(Exception exception)
    {
        errors.Report(exception, "handle an unexpected UI error");
        if (ExceptionPolicy.CanContinueAfterUnhandled(exception)) return true;
        TryEmergencyRecovery();
        return false;
    }

    public async Task<bool> PrepareCloseAsync()
    {
        if (_closeAllowed) return true;
        if (_closeInProgress) return false;
        _closeInProgress = true;
        try
        {
            await stateCoordinator.FlushAsync();
            if (!await viewModel.ConfirmPendingChangesAsync()) return false;
            preparePanelsForClose();
            await pluginRuntime.DisposeAsync();
            _closeAllowed = true;
            return true;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors.Report(exception, "close MERD");
            return false;
        }
        finally { _closeInProgress = false; }
    }

    private void TryEmergencyRecovery()
    {
        try
        {
            var snapshot = session.CreatePersistenceProjection(session.Snapshot.Project);
            snapshot = DocumentAssetReferences.RemoveUnreferenced(snapshot);
            var recoveryTask = Task.Run(() => recovery.SaveAsync(snapshot));
            if (!recoveryTask.Wait(TimeSpan.FromSeconds(5)))
                errors.Report(
                    new TimeoutException("Emergency recovery did not finish within five seconds."),
                    "write an emergency recovery snapshot", notifyUser: false);
        }
        catch (Exception exception) when (!ExceptionPolicy.IsFatal(exception))
        {
            errors.Report(exception, "write an emergency recovery snapshot", notifyUser: false);
        }
    }
}
