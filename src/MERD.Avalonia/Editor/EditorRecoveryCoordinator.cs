using MERD.Application.Abstractions;
using MERD.Editor.Contracts;

namespace MERD.Avalonia.Editor;

/// <summary>Re-establishes a valid page generation after a WebView timeout.</summary>
internal sealed class EditorRecoveryCoordinator(
    IErrorHandler errors,
    EditorPendingMessageQueue pending,
    EditorOperationRegistry operations,
    EditorPageSession pageSession,
    EditorWebViewLifecycle lifecycle,
    EditorSnapshotTransferBuffer snapshotTransfers,
    Func<IReadOnlyList<EditorPendingInsertion>> captureInsertions,
    Action<IReadOnlyList<EditorPendingInsertion>> restoreInsertions,
    Func<EditorEnvelope?> themeEnvelope)
{
    public void RecoverFromTimeout()
    {
        var nextGeneration = pageSession.Generation + 1;
        var rejectedCount = pending.PrepareForRecovery(nextGeneration);
        var deferred = captureInsertions()
            .Select(item => item with { Generation = nextGeneration })
            .ToArray();

        pageSession.Generation = nextGeneration;
        pageSession.IsDocumentReady = false;
        pageSession.CancelTransfer();
        lifecycle.ResetTrust();
        restoreInsertions(deferred);

        if (rejectedCount != 0)
        {
            errors.Report(
                new InvalidOperationException(
                    $"{rejectedCount} editor operation(s) could not be replayed after recovery."),
                "recover editor operations");
        }

        operations.FailSnapshots(new TimeoutException("The editor did not respond in time."));
        snapshotTransfers.Clear();

        if (themeEnvelope() is { } theme && !pending.Contains(EditorMessageTypes.SetTheme))
        {
            pending.Enqueue(theme, pageSession.Generation);
        }

        lifecycle.ReloadEditor();
    }
}
