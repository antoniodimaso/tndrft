using MERD.Domain;
using MERD.Application.Results;

namespace MERD.Application.Abstractions;

public interface IDocumentImporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default);
}

public interface IDocumentExporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default);
}


public interface IBackgroundDocumentConverter;

public sealed record DocumentExportWarning(string Code, string Message);

public interface IDocumentExportAnalyzer
{
    IReadOnlyList<DocumentExportWarning> Analyze(DocumentSnapshot snapshot);
}

public interface IMathRenderer
{
    byte[] RenderPng(string latex, double fontSizePt = 18d);
}
