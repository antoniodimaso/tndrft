using MERD.Application.Results;
using MERD.Domain;

namespace MERD.Application.Services;

internal sealed class DocumentSelectionState
{
    public Guid? CurrentPageNodeId { get; private set; }

    public void Reset(MerdProject project, DocumentIndex index)
        => CurrentPageNodeId = ResolveSavedPage(project, index);

    public OperationResult Select(DocumentIndex index, Guid pageNodeId, out bool changed)
    {
        if (!index.TryGetNode(pageNodeId, out var node) || node?.IsPage != true)
        {
            changed = false;
            return OperationResult.Failure("The selected node is not a page in the current document.");
        }

        changed = CurrentPageNodeId != pageNodeId;
        CurrentPageNodeId = pageNodeId;
        return OperationResult.Success();
    }

    private static Guid? ResolveSavedPage(MerdProject project, DocumentIndex index)
    {
        if (project.Document.LastActivePageNodeId is { } savedId
            && index.TryGetNode(savedId, out var savedNode)
            && savedNode?.IsPage == true)
        {
            return savedId;
        }

        return index.FirstPageId;
    }
}
