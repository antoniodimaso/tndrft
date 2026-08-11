using MERD.Domain;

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
