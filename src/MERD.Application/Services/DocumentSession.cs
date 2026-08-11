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
        _index = DocumentIndex.Build(_project, _changeVersion);
        LastChangedUtc = _clock.UtcNow;
    }

    public void Replace(MerdProject project, string? path, bool isDirty)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
        _snapshot = null;
        _changeVersion++;
        _index = DocumentIndex.Build(project, _changeVersion);
        CurrentPath = path;
        IsDirty = isDirty;
        CurrentPageNodeId = ResolveSavedPage(project);
        LastChangedUtc = _clock.UtcNow;
        ProjectChanged?.Invoke(this, EventArgs.Empty);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public MerdProject CaptureCurrentPageForSave(MerdProject target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var currentPage = CurrentPageNodeId is { } pageId
            ? target.Document.FindNode(pageId)
            : null;

        var resolvedPageId = currentPage?.IsPage == true ? currentPage.Id : target.Document.FindFirstPage()?.Id;
        return target with { Document = target.Document with { LastActivePageNodeId = resolvedPageId } };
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
        _project = _project with { Document = _project.Document with { ModifiedUtc = _clock.UtcNow } };
        _snapshot = null;
        LastChangedUtc = _clock.UtcNow;
        _changeVersion++;
        _index = _index.WithRevision(_changeVersion);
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

        var commandResult = command.Execute(_project);
        var result = commandResult.Operation;
        if (!result.Succeeded)
        {
            return result;
        }

        var candidate = commandResult.Project;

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
        var nextRevision = _changeVersion + 1;
        _index = command.ChangesStructure
            ? DocumentIndex.Build(candidate, nextRevision)
            : _index.Update(candidate, command.Changes, nextRevision);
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
            _project = _project with { Document = _project.Document with { ModifiedUtc = modifiedUtc } };
            _snapshot = null;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class UtcClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
