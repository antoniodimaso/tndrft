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

    public void Replace(MerdProject project, string? path, bool isDirty)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
        CurrentPath = path;
        IsDirty = isDirty;
        CurrentPageNodeId = project.Document.FindFirstPage()?.Id;
        LastChangedUtc = DateTimeOffset.UtcNow;
        StateChanged?.Invoke(this, EventArgs.Empty);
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

    public void MarkSaved(string path)
    {
        CurrentPath = path;
        IsDirty = false;
        _project.Document.ModifiedUtc = DateTimeOffset.UtcNow;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
