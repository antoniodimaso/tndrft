using tndrft.Application.Results;
using tndrft.Domain;

namespace tndrft.Application.Services;

internal sealed class DocumentSelectionState
{
    public Guid? CurrentPageNodeId { get; private set; }

    public void Reset(DocumentProject project, DocumentIndex index)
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

    public void Reconcile(DocumentIndex index)
    {
        if (CurrentPageNodeId is { } currentPageId
            && index.TryGetNode(currentPageId, out var currentPage)
            && currentPage?.IsPage == true)
        {
            return;
        }

        CurrentPageNodeId = index.FirstPageId;
    }

    public void Restore(Guid? pageNodeId) => CurrentPageNodeId = pageNodeId;

    private static Guid? ResolveSavedPage(DocumentProject project, DocumentIndex index)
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
