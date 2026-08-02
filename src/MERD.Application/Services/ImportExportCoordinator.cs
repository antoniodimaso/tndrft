using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public sealed class ImportExportCoordinator(
    IEnumerable<IDocumentImporter> importers,
    IEnumerable<IDocumentExporter> exporters,
    DocumentSession session,
    IErrorHandler? errors = null)
{
    private readonly IReadOnlyList<IDocumentImporter> _importers = importers.ToArray();
    private readonly IReadOnlyList<IDocumentExporter> _exporters = exporters.ToArray();

    public IReadOnlyList<string> ImportExtensions => SupportedExtensions(_importers.SelectMany(importer => importer.SupportedExtensions));
    public IReadOnlyList<string> ExportExtensions => SupportedExtensions(_exporters.SelectMany(exporter => exporter.SupportedExtensions));

    private static string[] SupportedExtensions(IEnumerable<string> extensions)
        => extensions
            .Where(extension => !string.IsNullOrWhiteSpace(extension))
            .Select(extension => extension.StartsWith('.') ? extension : $".{extension}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(extension => extension, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public async Task<OperationResult<MerdProject>> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path);
        var importer = _importers.FirstOrDefault(candidate =>
            candidate.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

        if (importer is null)
        {
            return OperationResult.Failure<MerdProject>($"Unsupported import format: {extension}");
        }

        try
        {
            var project = await importer.ImportAsync(path, cancellationToken).ConfigureAwait(true);
            var validationErrors = DomainRules.Validate(project);
            if (validationErrors.Count != 0)
            {
                throw new InvalidDataException(
                    "The imported document is invalid:" + Environment.NewLine
                    + string.Join(Environment.NewLine, validationErrors));
            }
            session.Replace(project, null, true);
            return OperationResult.Success(project);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            errors?.Report(exception, $"import document '{path}'", notifyUser: false);
            return OperationResult.Failure<MerdProject>(exception.Message);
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
            var validationErrors = DomainRules.Validate(session.Project);
            if (validationErrors.Count != 0)
            {
                throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
            }
            await DocumentExporterSafety.ExportAtomicallyAsync(
                exporter,
                session.Project,
                path,
                cancellationToken).ConfigureAwait(true);
            return OperationResult.Success();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            errors?.Report(exception, $"export document '{path}'", notifyUser: false);
            return OperationResult.Failure(exception.Message);
        }
    }
}
