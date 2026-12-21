using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Domain.Documents;
using tndrft.Presentation.Abstractions;

namespace tndrft.Avalonia.Services;

public sealed class EmergencyRecoveryWriter(
    DocumentSession session,
    IDocumentRecoveryService recovery,
    IPageEditorGateway editor,
    IErrorHandler errors,
    TimeSpan? editorSnapshotTimeout = null)
{
    private readonly TimeSpan _editorSnapshotTimeout = editorSnapshotTimeout ?? TimeSpan.FromMilliseconds(750);

    public async Task WriteAsync(CancellationToken cancellationToken = default)
    {
        if (editor.IsAttached)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_editorSnapshotTimeout);
            try
            {
                await editor.FlushAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                ReportEditorSnapshotFailure(new TimeoutException(
                    $"The editor snapshot exceeded {_editorSnapshotTimeout.TotalMilliseconds:F0} ms."));
            }
            catch (Exception exception) when (!ExceptionPolicy.IsFatal(exception))
            {
                ReportEditorSnapshotFailure(exception);
            }
        }
        else
        {
            ReportEditorSnapshotFailure(new InvalidOperationException("The editor WebView is not attached."));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = session.CreatePersistenceProjection();
        snapshot = DocumentAssetReferences.RemoveUnreferenced(snapshot);
        await recovery.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);

        void ReportEditorSnapshotFailure(Exception exception)
            => errors.Report(
                exception,
                "write emergency recovery from Domain snapshot (possible editor input loss)",
                notifyUser: false);
    }
}
