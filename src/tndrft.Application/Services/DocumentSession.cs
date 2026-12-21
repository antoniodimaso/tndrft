using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Domain;
using tndrft.Domain.Documents;

namespace tndrft.Application.Services;





public sealed class DocumentSession : IDisposable
{
    private readonly IClock _clock;
    private readonly DocumentStore _store;
    private readonly DocumentCommandDispatcher _commands;
    private readonly DocumentQueries _queries;
    private readonly DocumentSelectionState _selection = new();
    private readonly DocumentLifecycle _lifecycle;
    private readonly IProjectWorkspace? _workspace;
    private readonly Task _workspaceInitialization;
    private readonly SemaphoreSlim _mutationGate = new(1, 1);

    public DocumentIndex Index => _queries.Index;
    public DocumentSnapshot Snapshot => _queries.Snapshot;
    public string? CurrentPath => _lifecycle.CurrentPath;
    public bool IsDirty => _lifecycle.IsDirty;
    public DateTimeOffset LastChangedUtc => _lifecycle.LastChangedUtc;
    public Guid? CurrentPageNodeId => _selection.CurrentPageNodeId;
    public long ChangeVersion => _store.Revision;
    public PackagePublicationStatus PackageStatus { get; private set; } = PackagePublicationStatus.WorkingCopySaved;

    public event EventHandler? StateChanged;
    public event EventHandler? ProjectChanged;
    public event EventHandler? StructureChanged;
    public event EventHandler<DocumentChangedEventArgs>? DocumentChanged;

    public DocumentSession(IClock? clock = null, IProjectWorkspace? workspace = null)
    {
        _clock = clock ?? new UtcClock();
        _store = new DocumentStore(DocumentProject.CreateNew());
        _commands = new DocumentCommandDispatcher(_store, _clock);
        _queries = new DocumentQueries(_store);
        _lifecycle = new DocumentLifecycle(_clock);
        _workspace = workspace;
        _selection.Reset(_store.Project, _store.Index);

        // The editor is attached before the first user document is opened.  Keep
        // the initial in-memory document backed by a real workspace as well, so
        // its first snapshot can be committed while an Open operation is in
        // flight (or while a stale editor message is being drained).
        _workspaceInitialization = _workspace?.OpenAsync(null, _store.Project, _store.Revision)
            ?? Task.CompletedTask;
    }

    public async Task LoadDocumentAsync(
        DocumentProject project,
        string? path,
        bool isDirty,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _workspaceInitialization.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (_workspace is not null)
                await _workspace.OpenAsync(path, project, _store.Revision + 1, cancellationToken).ConfigureAwait(false);
            _store.Replace(project);
            _selection.Reset(project, _store.Index);
            _lifecycle.Replaced(path, isDirty);
            ProjectChanged?.Invoke(this, EventArgs.Empty);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        finally { _mutationGate.Release(); }
    }

    internal DocumentProject CreatePersistenceProjection()
        => DocumentLifecycle.CreatePersistenceProjection(_store.Project, _selection.CurrentPageNodeId);

    public async Task<PageContent?> LoadPageContentAsync(Guid pageNodeId, CancellationToken cancellationToken = default)
    {
        await _workspaceInitialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        var loaded = _workspace is null
            ? null
            : await _workspace.LoadPageAsync(pageNodeId, cancellationToken).ConfigureAwait(false);
        if (loaded is not null) return loaded;
        return _store.Index.TryGetNode(pageNodeId, out var node) ? node!.Page : null;
    }

    internal async Task CommitWorkingCopyAsync(DocumentProject projection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projection);
        await _workspaceInitialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (_workspace is not null)
            await _workspace.CommitAsync(projection, _store.Revision, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<DocumentProject?> TryRecoverWorkingCopyAsync(string path, CancellationToken cancellationToken = default)
    {
        await _workspaceInitialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        return _workspace is null
            ? null
            : await _workspace.TryRecoverAsync(path, cancellationToken).ConfigureAwait(false);
    }

    internal void SetPackageStatus(PackagePublicationStatus status)
    {
        PackageStatus = status;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyPendingEditorChanges()
    {
        _lifecycle.Changed();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<OperationResult> SelectPageAsync(Guid pageNodeId, CancellationToken cancellationToken = default)
    {
        await _workspaceInitialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        var previous = _selection.CurrentPageNodeId;
        var result = _selection.Select(_store.Index, pageNodeId, out var changed);
        if (result.Succeeded && changed)
        {
            try
            {
                if (_workspace is not null)
                    await _workspace.SetActivePageAsync(_selection.CurrentPageNodeId, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                _selection.Restore(previous);
                throw;
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        return result;
    }

    public async Task<OperationResult<T>> ExecuteAsync<T>(
        IDocumentCommand<T> command,
        long? expectedRevision = null,
        CancellationToken cancellationToken = default)
    {
        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
        await _workspaceInitialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        var previousProject = _store.Project;
        var previousRevision = _store.Revision;
        var previousIndex = _store.Index;
        var result = _commands.Execute(command, expectedRevision, out var change);
        if (!result.Succeeded || change is null) return result;

        try
        {
            if (_workspace is not null)
                await _workspace.CommitAsync(
                    _store.Project,
                    _store.Revision,
                    change.Changes,
                    cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            || ExceptionPolicy.IsOperational(exception))
        {
            _store.Restore(previousProject, previousRevision, previousIndex);
            return OperationResult.Failure<T>(
                $"Could not commit the document change: {exception.Message}",
                new OperationError(
                    "document.workspace-commit-failed",
                    "The document change could not be committed to the local workspace.",
                    "commit",
                    nameof(DocumentSession),
                    DocumentId: previousProject.Document.Id));
        }

        _lifecycle.Changed();
        if (command.ChangesStructure)
        {
            _selection.Reconcile(_store.Index);
            StructureChanged?.Invoke(this, EventArgs.Empty);
        }
        DocumentChanged?.Invoke(this, change);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return result;
        }
        finally { _mutationGate.Release(); }
    }

    internal async Task MarkSavedAsync(
        string path,
        DateTimeOffset modifiedUtc,
        long savedChangeVersion,
        DocumentProject persistedProject,
        CancellationToken cancellationToken = default)
    {
        await _workspaceInitialization.WaitAsync(cancellationToken).ConfigureAwait(false);
        var savedCurrentRevision = _store.Revision == savedChangeVersion;
        _store.RebindPersistedAssets(persistedProject);
        _store.MarkSaved(modifiedUtc, savedChangeVersion);
        if (savedCurrentRevision && _workspace is not null)
            await _workspace.MarkPackagePublishedAsync(path, savedChangeVersion, cancellationToken).ConfigureAwait(false);
        _lifecycle.Saved(path, savedCurrentRevision);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void MarkWorkingCopySaved(string path, DateTimeOffset modifiedUtc, long savedChangeVersion)
    {
        _store.MarkSaved(modifiedUtc, savedChangeVersion);
        _lifecycle.Saved(path, _store.Revision == savedChangeVersion);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class UtcClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }

    public void Dispose()
    {
        _mutationGate.Dispose();
        if (_workspace is IDisposable disposableWorkspace) disposableWorkspace.Dispose();
    }
}
