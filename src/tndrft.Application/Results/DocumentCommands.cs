using tndrft.Domain;
using tndrft.Domain.Documents;

namespace tndrft.Application.Results;

public sealed record DocumentCommandResult<T>(DocumentProject Project, OperationResult<T> Operation)
;

public static class DocumentCommandResult
{
    public static DocumentCommandResult<T> Success<T>(DocumentProject project, T value)
        => new(project, OperationResult.Success(value));

    public static DocumentCommandResult<T> Failure<T>(DocumentProject project, string error)
        => new(project, OperationResult.Failure<T>(error));
}


public interface IDocumentCommand<T>
{
    DocumentCommandResult<T> Execute(DocumentProject project);
    bool ChangesStructure => false;
    DocumentChangeSet Changes => ChangesStructure ? DocumentChangeSet.Structure : DocumentChangeSet.Document;
}

public sealed class ReplacePageContentCommand(Guid pageContentId, PageContent content) : IDocumentCommand<bool>
{
    public DocumentChangeSet Changes { get; } = new(
        [], [pageContentId], [], [], System.Collections.Immutable.ImmutableHashSet.Create<string>(StringComparer.Ordinal));

    public DocumentCommandResult<bool> Execute(DocumentProject project)
    {
        var current = project.Document.Traverse()
            .Select(node => node.Page)
            .FirstOrDefault(page => page?.Id == pageContentId);
        if (ReferenceEquals(current, content))
        {
            return DocumentCommandResult.Success(project, true);
        }

        if (!TryReplace(project.Document.Nodes, pageContentId, content, out var nodes))
            return DocumentCommandResult.Failure<bool>(project, "The edited page no longer exists.");
        var updated = project.WithDocument(project.Document.WithNodes(nodes));
        updated = DocumentAssetReferences.RemoveUnreferenced(updated);
        return DocumentCommandResult.Success(updated, true);
    }

    private static bool TryReplace(
        System.Collections.Immutable.ImmutableArray<DocumentNode> source,
        Guid pageId,
        PageContent content,
        out System.Collections.Immutable.ImmutableArray<DocumentNode> result)
    {
        for (var index = 0; index < source.Length; index++)
        {
            var node = source[index];
            if (node.Page?.Id == pageId)
            {
                result = source.SetItem(index, node.WithPage(content));
                return true;
            }
            if (TryReplace(node.Children, pageId, content, out var children))
            {
                result = source.SetItem(index, node.WithChildren(children));
                return true;
            }
        }
        result = source;
        return false;
    }
}
