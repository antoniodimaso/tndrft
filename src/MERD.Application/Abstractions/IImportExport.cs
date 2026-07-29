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

public interface IMathRenderer
{
    byte[] RenderPng(string latex, double fontSizePt = 18d);
}
