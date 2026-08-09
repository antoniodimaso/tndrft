using MERD.Domain;

namespace MERD.Application.Abstractions;

public interface IDocumentImporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    Task<MerdProject> ImportAsync(string path, CancellationToken cancellationToken = default);
}

public interface IDocumentExporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    Task ExportAsync(MerdProject project, string path, CancellationToken cancellationToken = default);
}

/// <summary>Marks a synchronous, CPU-heavy converter that should run on a worker thread.</summary>
public interface IBackgroundDocumentConverter;

public sealed record DocumentExportWarning(string Code, string Message);

public interface IDocumentExportAnalyzer
{
    IReadOnlyList<DocumentExportWarning> Analyze(MerdProject project);
}

public interface IMathRenderer
{
    byte[] RenderPng(string latex, double fontSizePt = 18d);
}
