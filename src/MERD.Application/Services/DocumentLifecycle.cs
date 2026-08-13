using MERD.Application.Abstractions;
using MERD.Domain;

namespace MERD.Application.Services;

internal sealed class DocumentLifecycle(IClock clock)
{
    public string? CurrentPath { get; private set; }
    public bool IsDirty { get; private set; }
    public DateTimeOffset LastChangedUtc { get; private set; } = clock.UtcNow;

    public void Replaced(string? path, bool isDirty)
    {
        CurrentPath = path;
        IsDirty = isDirty;
        LastChangedUtc = clock.UtcNow;
    }

    public void Changed()
    {
        IsDirty = true;
        LastChangedUtc = clock.UtcNow;
    }

    public void Saved(string path, bool savedCurrentRevision)
    {
        CurrentPath = path;
        if (savedCurrentRevision) IsDirty = false;
    }

    public static MerdProject CreatePersistenceProjection(MerdProject target, Guid? selectedPageNodeId)
    {
        ArgumentNullException.ThrowIfNull(target);
        var selected = selectedPageNodeId is { } pageId ? target.Document.FindNode(pageId) : null;
        var resolvedPageId = selected?.IsPage == true ? selected.Id : target.Document.FindFirstPage()?.Id;
        return target with { Document = target.Document with { LastActivePageNodeId = resolvedPageId } };
    }
}
