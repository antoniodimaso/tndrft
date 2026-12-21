using tndrft.Application.Abstractions;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Loading;
using tndrft.Presentation.ViewModels;

namespace tndrft.Avalonia.Views;


internal sealed class MainWindowLifecycleCoordinator(
    IErrorHandler errors,
    EmergencyRecoveryWriter emergencyRecovery,
    MainWindowViewModel viewModel,
    Func<CancellationToken, Task> prepareWorkspaceForClose,
    PluginLoader pluginRuntime)
{
    private bool _closeAllowed;
    private bool _closeInProgress;

    public bool CloseAllowed => _closeAllowed;

    public async Task<bool> HandleUnhandledExceptionAsync(Exception exception)
    {
        errors.Report(exception, "handle an unexpected UI error");
        if (ExceptionPolicy.CanContinueAfterUnhandled(exception)) return true;
        await WriteEmergencyRecoveryAsync().ConfigureAwait(false);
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
            await prepareWorkspaceForClose(CancellationToken.None).ConfigureAwait(true);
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
            errors.Report(exception, "close Typendraft");
            return false;
        }
        finally { _closeInProgress = false; }
    }

    private async Task WriteEmergencyRecoveryAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await emergencyRecovery.WriteAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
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
