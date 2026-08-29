using MERD.Application.Abstractions;
using MERD.Avalonia.Services;
using MERD.Extensibility.Loading;
using MERD.Presentation.ViewModels;

namespace MERD.Avalonia.Views;


internal sealed class MainWindowLifecycleCoordinator(
    IErrorHandler errors,
    EmergencyRecoveryWriter emergencyRecovery,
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
            if (!await viewModel.ConfirmPendingChangesAsync()) return false;
            preparePanelsForClose();
            await pluginRuntime.DisposeAsync();
            _closeAllowed = true;
            return true;
        }
        catch (Exception exception) when (!ExceptionPolicy.IsFatal(exception))
        {
            // Closing is an application boundary. A recoverable failure while
            // flushing the editor or disposing a plug-in must cancel closing
            // and remain visible, rather than escaping an async-void window
            // event and terminating the process.
            errors.Report(exception, "close MERD");
            return false;
        }
        finally { _closeInProgress = false; }
    }

    private void TryEmergencyRecovery()
    {
        try
        {
            var recoveryTask = Task.Run(() => emergencyRecovery.WriteAsync());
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
