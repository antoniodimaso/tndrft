using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

internal sealed class DocumentCommandDispatcher(DocumentStore store, IClock clock)
{
    public OperationResult<T> Execute<T>(
        IDocumentCommand<T> command,
        long? expectedRevision,
        out DocumentChangedEventArgs? change)
    {
        ArgumentNullException.ThrowIfNull(command);
        change = null;
        if (expectedRevision is { } revision && revision != store.Revision)
        {
            return OperationResult.Failure<T>(
                $"The document changed from revision {revision} to {store.Revision} before the command could be applied.",
                new OperationError(
                    "document.revision-conflict",
                    "The document changed before the operation could be applied.",
                    "execute",
                    nameof(DocumentCommandDispatcher),
                    DocumentId: store.Project.Document.Id,
                    Severity: OperationErrorSeverity.Warning));
        }

        var commandResult = command.Execute(store.Project);
        if (!commandResult.Operation.Succeeded) return commandResult.Operation;

        // Immutable commands represent a successful no-op by returning the
        // current project instance. Do not manufacture a new revision for it:
        // doing so would mark the document dirty even though its content did
        // not change.
        if (ReferenceEquals(commandResult.Project, store.Project))
        {
            return commandResult.Operation;
        }

        var validationErrors = DomainRules.Validate(commandResult.Project);
        if (validationErrors.Count != 0)
        {
            return OperationResult.Failure<T>(
                string.Join(Environment.NewLine, validationErrors),
                new OperationError(
                    "document.invalid-command-result",
                    "The operation produced an invalid document.",
                    "validate",
                    nameof(DocumentCommandDispatcher),
                    DocumentId: store.Project.Document.Id));
        }

        var revisions = store.Apply(
            commandResult.Project,
            command.Changes,
            command.ChangesStructure,
            clock.UtcNow);
        change = new DocumentChangedEventArgs(revisions.PreviousRevision, revisions.Revision, command.Changes);
        return commandResult.Operation;
    }
}
