using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;

namespace MERD.Application.Services;

/// <summary>
/// Public composition facade for document state. Storage, commands, queries,
/// selection and lifecycle are owned by dedicated internal components.
/// </summary>
public sealed class DocumentSession
{
    private readonly IClock _clock;
    private readonly DocumentStore _store;
    private readonly DocumentCommandDispatcher _commands;
    private readonly DocumentQueries _queries;
    private readonly DocumentSelectionState _selection = new();
    private readonly DocumentLifecycle _lifecycle;

    public DocumentIndex Index => _queries.Index;
    public DocumentSnapshot Snapshot => _queries.Snapshot;
    public string? CurrentPath => _lifecycle.CurrentPath;
    public bool IsDirty => _lifecycle.IsDirty;
    public DateTimeOffset LastChangedUtc => _lifecycle.LastChangedUtc;
    public Guid? CurrentPageNodeId => _selection.CurrentPageNodeId;
    public long ChangeVersion => _store.Revision;

    public event EventHandler? StateChanged;
    public event EventHandler? ProjectChanged;
    public event EventHandler? StructureChanged;
    public event EventHandler<DocumentChangedEventArgs>? DocumentChanged;

    public DocumentSession(IClock? clock = null)
    {
        _clock = clock ?? new UtcClock();
        _store = new DocumentStore(MerdProject.CreateNew());
        _commands = new DocumentCommandDispatcher(_store, _clock);
        _queries = new DocumentQueries(_store);
        _lifecycle = new DocumentLifecycle(_clock);
        _selection.Reset(_store.Project);
    }

    public void Replace(MerdProject project, string? path, bool isDirty)
    {
        ArgumentNullException.ThrowIfNull(project);
        _store.Replace(project);
        _selection.Reset(project);
        _lifecycle.Replaced(path, isDirty);
        ProjectChanged?.Invoke(this, EventArgs.Empty);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public MerdProject CaptureCurrentPageForSave(MerdProject target)
        => DocumentLifecycle.CreatePersistenceProjection(target, _selection.CurrentPageNodeId);

    public void MarkDirty()
    {
        var revisions = _store.Touch(_clock.UtcNow);
        _lifecycle.Changed();
        StateChanged?.Invoke(this, EventArgs.Empty);
        DocumentChanged?.Invoke(this, new DocumentChangedEventArgs(
            revisions.PreviousRevision, revisions.Revision, DocumentChangeSet.Document));
    }

    public OperationResult SelectPage(Guid pageNodeId)
    {
        var result = _selection.Select(_store.Project, pageNodeId, out var changed);
        if (result.Succeeded && changed) StateChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    public OperationResult<T> Execute<T>(IDocumentCommand<T> command, long? expectedRevision = null)
    {
        var result = _commands.Execute(command, expectedRevision, out var change);
        if (!result.Succeeded || change is null) return result;

        _lifecycle.Changed();
        if (command.ChangesStructure) StructureChanged?.Invoke(this, EventArgs.Empty);
        DocumentChanged?.Invoke(this, change);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    public void MarkSaved(string path, DateTimeOffset modifiedUtc, long savedChangeVersion)
    {
        var savedCurrentRevision = _store.Revision == savedChangeVersion;
        _store.MarkSaved(modifiedUtc, savedChangeVersion);
        _lifecycle.Saved(path, savedCurrentRevision);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class UtcClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
