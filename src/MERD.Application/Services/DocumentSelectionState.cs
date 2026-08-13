using MERD.Application.Results;
using MERD.Domain;

namespace MERD.Application.Services;

internal sealed class DocumentSelectionState
{
    public Guid? CurrentPageNodeId { get; private set; }

    public void Reset(MerdProject project) => CurrentPageNodeId = ResolveSavedPage(project);

    public OperationResult Select(MerdProject project, Guid pageNodeId, out bool changed)
    {
        if (project.Document.FindNode(pageNodeId) is not { IsPage: true })
        {
            changed = false;
            return OperationResult.Failure("The selected node is not a page in the current document.");
        }

        changed = CurrentPageNodeId != pageNodeId;
        CurrentPageNodeId = pageNodeId;
        return OperationResult.Success();
    }

    private static Guid? ResolveSavedPage(MerdProject project)
    {
        if (project.Document.LastActivePageNodeId is { } savedId
            && project.Document.FindNode(savedId)?.IsPage == true)
        {
            return savedId;
        }

        return project.Document.FindFirstPage()?.Id;
    }
}
