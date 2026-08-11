using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;

namespace MERD.Application.Services;

public sealed class DocumentSession
{
    private readonly IClock _clock;
    private MerdProject _project = MerdProject.CreateNew();
    private DocumentIndex _index;
    private long _changeVersion;

    public MerdProject Project => _project;
    public DocumentIndex Index => _index;
    public DocumentSnapshot Snapshot => DocumentSnapshot.Create(_project, _changeVersion);
    public string? CurrentPath { get; private set; }
    public bool IsDirty { get; private set; }
    public DateTimeOffset LastChangedUtc { get; private set; }
    public Guid? CurrentPageNodeId { get; private set; }
    public long ChangeVersion => _changeVersion;

    public event EventHandler? StateChanged;
    public event EventHandler? ProjectChanged;
    public event EventHandler? StructureChanged;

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

    public OperationResult<T> Execute<T>(IDocumentCommand<T> command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var result = command.Execute(_project);
        if (!result.Succeeded)
        {
            return result;
        }

        if (command.ChangesStructure)
        {
            MarkStructureChanged();
        }
        else
        {
            MarkDirty();
        }
        return result;
    }

    public void MarkSaved(string path, DateTimeOffset modifiedUtc, long savedChangeVersion)
    {
        CurrentPath = path;
        if (_changeVersion == savedChangeVersion)
        {
            IsDirty = false;
            _project.Document.ModifiedUtc = modifiedUtc;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class UtcClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
