using System.Collections.Immutable;
using tndrft.Domain;

namespace tndrft.Application.Abstractions;

public interface IDocumentExportPublisher
{
    Task PublishAsync(
        IDocumentExporter exporter,
        DocumentProject project,
        string path,
        CancellationToken cancellationToken = default);
}

public sealed class DocumentExportCleanupException : IOException
{
    public DocumentExportCleanupException(IReadOnlyList<Exception> failures)
        : base("The export completed, but one or more temporary artifacts could not be removed.",
            failures.Count == 1 ? failures[0] : new AggregateException(failures))
        => Failures = failures.ToImmutableArray();

    public ImmutableArray<Exception> Failures { get; }
}

public sealed class DocumentExportTransactionException : IOException
{
    public DocumentExportTransactionException(Exception operationFailure, IReadOnlyList<Exception> cleanupFailures)
        : base("The export failed and cleanup also reported one or more failures.", operationFailure)
        => CleanupFailures = cleanupFailures.ToImmutableArray();

    public ImmutableArray<Exception> CleanupFailures { get; }
}
