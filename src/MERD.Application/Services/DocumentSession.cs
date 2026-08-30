using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Documents;

namespace MERD.Application.Services;





public sealed class DocumentSession
{
    private readonly IClock _clock;
    private readonly DocumentStore _store;
    private readonly DocumentCommandDispatcher _commands;
    private readonly DocumentQueries _queries;
    private readonly DocumentSelectionState _selection = new();
    private readonly DocumentLifecycle _lifecycle;
    private readonly IProjectWorkspace? _workspace;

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
        _workspace?.Open(null, _store.Project, _store.Revision);
    }

    public void LoadDocument(DocumentProject project, string? path, bool isDirty)
    {
        ArgumentNullException.ThrowIfNull(project);
        _workspace?.Open(path, project, _store.Revision + 1);
        _store.Replace(project);
        _selection.Reset(project, _store.Index);
        _lifecycle.Replaced(path, isDirty);
        ProjectChanged?.Invoke(this, EventArgs.Empty);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal DocumentProject CreatePersistenceProjection()
        => DocumentLifecycle.CreatePersistenceProjection(_store.Project, _selection.CurrentPageNodeId);

    public PageContent? LoadPageContent(Guid pageNodeId)
    {
        var loaded = _workspace?.LoadPage(pageNodeId);
        if (loaded is not null) return loaded;
        return _store.Index.TryGetNode(pageNodeId, out var node) ? node!.Page : null;
    }

    internal void CommitWorkingCopy(DocumentProject projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        _workspace?.Commit(projection, _store.Revision);
    }

    internal DocumentProject? TryRecoverWorkingCopy(string path)
        => _workspace?.TryRecover(path);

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

    public OperationResult SelectPage(Guid pageNodeId)
    {
        var result = _selection.Select(_store.Index, pageNodeId, out var changed);
        if (result.Succeeded && changed)
        {
            _workspace?.SetActivePage(_selection.CurrentPageNodeId);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        return result;
    }

    public OperationResult<T> Execute<T>(IDocumentCommand<T> command, long? expectedRevision = null)
    {
        var previousProject = _store.Project;
        var previousRevision = _store.Revision;
        var previousIndex = _store.Index;
        var result = _commands.Execute(command, expectedRevision, out var change);
        if (!result.Succeeded || change is null) return result;

        try
        {
            _workspace?.Commit(_store.Project, _store.Revision, change.Changes);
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

    internal void MarkSaved(
        string path,
        DateTimeOffset modifiedUtc,
        long savedChangeVersion,
        DocumentProject persistedProject)
    {
        var savedCurrentRevision = _store.Revision == savedChangeVersion;
        _store.RebindPersistedAssets(persistedProject);
        _store.MarkSaved(modifiedUtc, savedChangeVersion);
        if (savedCurrentRevision) _workspace?.MarkPackagePublished(path, savedChangeVersion);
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
}
