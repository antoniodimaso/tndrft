using MERD.Application.Abstractions;

namespace MERD.Application.Services;

public sealed class AutosaveCoordinator(
    DocumentSession session,
    IAutosaveStore store,
    IClock clock)
{
    private DateTimeOffset? _lastAutosavedChangeUtc;
    public async Task<bool> SaveIfNeededAsync(CancellationToken cancellationToken = default)
    {
        if (!session.IsDirty)
        {
            return false;
        }

        var delay = TimeSpan.FromSeconds(Math.Max(5, session.Project.Document.Settings.AutosaveSeconds));
        if (clock.UtcNow - session.LastChangedUtc < delay ||
            _lastAutosavedChangeUtc is not null && _lastAutosavedChangeUtc >= session.LastChangedUtc)
        {
            return false;
        }

        await store.SaveAsync(session.Project, session.CurrentPath, cancellationToken).ConfigureAwait(false);
        _lastAutosavedChangeUtc = session.LastChangedUtc;
        return true;
    }

    public Task<AutosaveCandidate?> FindLatestAsync(CancellationToken cancellationToken = default)
        => store.FindLatestAsync(cancellationToken);

    public Task DeleteCurrentAsync(CancellationToken cancellationToken = default)
        => store.DeleteAsync(session.Project.Document.Id, cancellationToken);

    public Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default)
        => store.DeleteAsync(documentId, cancellationToken);
}
