using MERD.Domain;

namespace MERD.Application.Services;

public sealed class DocumentSession
{
    private MerdProject _project = MerdProject.CreateNew();

    public MerdProject Project => _project;
    public string? CurrentPath { get; private set; }
    public bool IsDirty { get; private set; }
    public DateTimeOffset LastChangedUtc { get; private set; } = DateTimeOffset.UtcNow;
    public Guid? CurrentPageNodeId { get; set; }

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
        ProjectChanged?.Invoke(this, EventArgs.Empty);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }


    public void CaptureCurrentPageForSave()
    {
        var currentPage = CurrentPageNodeId is { } pageId
            ? _project.Document.FindNode(pageId)
            : null;

        _project.Document.LastActivePageNodeId = currentPage?.IsPage == true
            ? currentPage.Id
            : _project.Document.FindFirstPage()?.Id;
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

    public void MarkSaved(string path)
    {
        CurrentPath = path;
        IsDirty = false;
        _project.Document.ModifiedUtc = DateTimeOffset.UtcNow;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
