using MERD.Domain;
using MERD.Domain.Documents;

namespace MERD.Application.Results;

/// <summary>
/// A document mutation executed by the session. Commands are the only supported
/// application boundary for changing the active aggregate.
/// </summary>
public interface IDocumentCommand<T>
{
    OperationResult<T> Execute(MerdProject project);
    bool ChangesStructure => false;
    DocumentChangeSet Changes => ChangesStructure
        ? DocumentChangeSet.Structure
        : DocumentChangeSet.Document;
}

public sealed class ReplacePageContentCommand(Guid pageContentId, PageContent content) : IDocumentCommand<bool>
{
    public DocumentChangeSet Changes { get; } = new(
        new HashSet<Guid>(),
        new HashSet<Guid> { pageContentId },
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<string>(StringComparer.Ordinal));

    public OperationResult<bool> Execute(MerdProject project)
    {
        var owner = project.Document.Traverse().FirstOrDefault(node => node.Page?.Id == pageContentId);
        if (owner is null) return OperationResult.Failure<bool>("The edited page no longer exists.");
        owner.Page = Clone(content);
        DocumentAssetReferences.RemoveUnreferenced(project);
        return OperationResult.Success(true);
    }

    private static PageContent Clone(PageContent source)
    {
        var project = new MerdProject
        {
            Document = new MerdDocument { Nodes = [new DocumentNode { Kind = DocumentNodeKind.Page, Page = source }] }
        };
        return Services.ProjectSnapshot.Create(project).Document.Nodes.Single().Page!;
    }
}
