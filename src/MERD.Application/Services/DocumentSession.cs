using MERD.Domain;

namespace MERD.Application.Services;

public sealed class DocumentSession
{
    private MerdProject _project = MerdProject.CreateNew();
    private long _changeVersion;

    public MerdProject Project => _project;
    public string? CurrentPath { get; private set; }
    public bool IsDirty { get; private set; }
    public DateTimeOffset LastChangedUtc { get; private set; } = DateTimeOffset.UtcNow;
    public Guid? CurrentPageNodeId { get; set; }
    public long ChangeVersion => _changeVersion;

    public event EventHandler? StateChanged;
    public event EventHandler? ProjectChanged;
    public event EventHandler? StructureChanged;

    public void Replace(MerdProject project, string? path, bool isDirty)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
        CurrentPath = path;
        IsDirty = isDirty;
        CurrentPageNodeId = ResolveSavedPage(project);
        LastChangedUtc = DateTimeOffset.UtcNow;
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
        _project.Document.ModifiedUtc = DateTimeOffset.UtcNow;
        LastChangedUtc = DateTimeOffset.UtcNow;
        _changeVersion++;
        if (!IsDirty)
        {
            IsDirty = true;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MarkStructureChanged()
    {
        MarkDirty();
        StructureChanged?.Invoke(this, EventArgs.Empty);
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
}
