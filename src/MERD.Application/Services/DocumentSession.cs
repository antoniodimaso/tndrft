using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public sealed class DocumentSession
{
    private readonly IClock _clock;
    private MerdProject _project = MerdProject.CreateNew();
    private DocumentIndex _index;
    private DocumentSnapshot? _snapshot;
    private long _changeVersion;

    internal MerdProject Project => _project;
    public DocumentIndex Index => _index;
    public DocumentSnapshot Snapshot => _snapshot ??= DocumentSnapshot.Create(_project, _changeVersion);
    public string? CurrentPath { get; private set; }
    public bool IsDirty { get; private set; }
    public DateTimeOffset LastChangedUtc { get; private set; }
    public Guid? CurrentPageNodeId { get; private set; }
    public long ChangeVersion => _changeVersion;

    public event EventHandler? StateChanged;
    public event EventHandler? ProjectChanged;
    public event EventHandler? StructureChanged;
    public event EventHandler<DocumentChangedEventArgs>? DocumentChanged;

    public DocumentSession(IClock? clock = null)
    {
        _clock = clock ?? new UtcClock();
        _index = DocumentIndex.Build(_project);
        LastChangedUtc = _clock.UtcNow;
    }

    public void Replace(MerdProject project, string? path, bool isDirty)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
        _snapshot = null;
        _index = DocumentIndex.Build(project);
        CurrentPath = path;
        IsDirty = isDirty;
        CurrentPageNodeId = ResolveSavedPage(project);
        LastChangedUtc = _clock.UtcNow;
        _changeVersion++;
        ProjectChanged?.Invoke(this, EventArgs.Empty);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CaptureCurrentPageForSave(MerdProject target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var currentPage = CurrentPageNodeId is { } pageId
            ? target.Document.FindNode(pageId)
            : null;

        target.Document.LastActivePageNodeId = currentPage?.IsPage == true
            ? currentPage.Id
            : target.Document.FindFirstPage()?.Id;
    }

    private static Guid? ResolveSavedPage(MerdProject project)
    {
        if (project.Document.LastActivePageNodeId is { } savedId &&
            project.Document.FindNode(savedId)?.IsPage == true)
        {
            return savedId;
        }

        return project.Document.FindFirstPage()?.Id;
    }

    public void MarkDirty()
    {
        _project.Document.ModifiedUtc = _clock.UtcNow;
        _snapshot = null;
        LastChangedUtc = _clock.UtcNow;
        _changeVersion++;
        if (!IsDirty)
        {
            IsDirty = true;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public OperationResult SelectPage(Guid pageNodeId)
    {
        if (_project.Document.FindNode(pageNodeId) is not { IsPage: true })
        {
            return OperationResult.Failure("The selected node is not a page in the current document.");
        }

        if (CurrentPageNodeId == pageNodeId)
        {
            return OperationResult.Success();
        }

        CurrentPageNodeId = pageNodeId;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return OperationResult.Success();
    }

    public void MarkStructureChanged()
    {
        _index = DocumentIndex.Build(_project);
        MarkDirty();
        StructureChanged?.Invoke(this, EventArgs.Empty);
    }

    public OperationResult<T> Execute<T>(IDocumentCommand<T> command, long? expectedRevision = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (expectedRevision is { } revision && revision != _changeVersion)
        {
            return OperationResult.Failure<T>(
                $"The document changed from revision {revision} to {_changeVersion} before the command could be applied.",
                new OperationError(
                    "document.revision-conflict",
                    "The document changed before the operation could be applied.",
                    "execute",
                    nameof(DocumentSession),
                    DocumentId: _project.Document.Id,
                    Severity: OperationErrorSeverity.Warning));
        }

        // The current Domain model is still mutable. Execute against an isolated
        // candidate so a failed command can never leak a partial mutation into
        // the active session. Once the aggregate is immutable this clone becomes
        // an O(1) reference transition without changing the command contract.
        var candidate = ProjectSnapshot.Create(_project);
        var result = command.Execute(candidate);
        if (!result.Succeeded)
        {
            return result;
        }

        var validationErrors = DomainRules.Validate(candidate);
        if (validationErrors.Count != 0)
        {
            return OperationResult.Failure<T>(
                string.Join(Environment.NewLine, validationErrors),
                new OperationError(
                    "document.invalid-command-result",
                    "The operation produced an invalid document.",
                    "validate",
                    nameof(DocumentSession),
                    DocumentId: _project.Document.Id));
        }

        var previousRevision = _changeVersion;
        _project = candidate;
        _index = command.ChangesStructure ? DocumentIndex.Build(candidate) : _index.Update(candidate, command.Changes);
        MarkDirty();
        if (command.ChangesStructure) StructureChanged?.Invoke(this, EventArgs.Empty);
        DocumentChanged?.Invoke(this, new DocumentChangedEventArgs(previousRevision, _changeVersion, command.Changes));
        return result;
    }

    public void MarkSaved(string path, DateTimeOffset modifiedUtc, long savedChangeVersion)
    {
        CurrentPath = path;
        if (_changeVersion == savedChangeVersion)
        {
            IsDirty = false;
            _project.Document.ModifiedUtc = modifiedUtc;
            _snapshot = null;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class UtcClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
