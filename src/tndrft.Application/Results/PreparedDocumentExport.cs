using System.Collections.Immutable;
using tndrft.Application.Abstractions;

namespace tndrft.Application.Results;

public sealed class PreparedDocumentExport
{
    internal PreparedDocumentExport(
        IDocumentExporter exporter,
        DocumentSnapshot snapshot,
        ImmutableArray<DocumentExportWarning> warnings)
    {
        Exporter = exporter;
        Snapshot = snapshot;
        Warnings = warnings;
    }

    internal IDocumentExporter Exporter { get; }
    internal DocumentSnapshot Snapshot { get; }
    public ImmutableArray<DocumentExportWarning> Warnings { get; }
}
