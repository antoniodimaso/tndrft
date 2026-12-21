using tndrft.Application.Abstractions;
using tndrft.Application.Services;

namespace tndrft.Presentation.Services;

public sealed class DocumentClosePipeline(
    DocumentSession session,
    IDocumentStateCoordinator stateCoordinator,
    IMessageService messages,
    IDocumentRecoveryService recovery,
    IProjectPackagePublisher? publisher = null)
{
    public async Task<bool> PrepareAsync(
        Func<CancellationToken, Task<bool>> save,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(save);
        await stateCoordinator.FlushAsync(cancellationToken).ConfigureAwait(true);
        if (publisher is not null)
            await publisher.WaitForIdleAsync(cancellationToken).ConfigureAwait(true);
        if (!session.IsDirty) return true;

        var choice = await messages.AskSaveChangesAsync().ConfigureAwait(true);
        if (choice == UnsavedChangesChoice.Save)
        {
            var saved = await save(cancellationToken).ConfigureAwait(true);
            if (saved && publisher is not null)
                await publisher.WaitForIdleAsync(cancellationToken).ConfigureAwait(true);
            return saved;
        }
        if (choice == UnsavedChangesChoice.Discard)
        {
            await recovery.DeleteAsync(session.Snapshot.DocumentId, cancellationToken).ConfigureAwait(true);
            return true;
        }
        return false;
    }
}
