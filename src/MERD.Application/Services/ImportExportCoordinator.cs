using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;

namespace MERD.Application.Services;

public sealed class ImportExportCoordinator(
    IEnumerable<IDocumentImporter> importers,
    IEnumerable<IDocumentExporter> exporters,
    DocumentSession session)
{
    private readonly IReadOnlyList<IDocumentImporter> _importers = importers.ToArray();
    private readonly IReadOnlyList<IDocumentExporter> _exporters = exporters.ToArray();

    public async Task<OperationResult<MerdProject>> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path);
        var importer = _importers.FirstOrDefault(candidate =>
            candidate.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

        if (importer is null)
        {
            return OperationResult<MerdProject>.Failure($"Unsupported import format: {extension}");
        }

        try
        {
            var project = await importer.ImportAsync(path, cancellationToken).ConfigureAwait(false);
            session.Replace(project, null, true);
            return OperationResult<MerdProject>.Success(project);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return OperationResult<MerdProject>.Failure(exception.Message);
        }
    }

    public async Task<OperationResult> ExportAsync(string path, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path);
        var exporter = _exporters.FirstOrDefault(candidate =>
            candidate.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

        if (exporter is null)
        {
            return OperationResult.Failure($"Unsupported export format: {extension}");
        }

        try
        {
            await exporter.ExportAsync(session.Project, path, cancellationToken).ConfigureAwait(false);
            return OperationResult.Success();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return OperationResult.Failure(exception.Message);
        }
    }
}
