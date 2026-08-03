using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public sealed class ImportExportCoordinator(
    IEnumerable<IDocumentImporter> importers,
    IEnumerable<IDocumentExporter> exporters,
    DocumentSession session,
    IErrorHandler? errors = null,
    DocumentOperationGate? operations = null)
{
    private readonly IReadOnlyList<IDocumentImporter> _importers = importers.ToArray();
    private readonly IReadOnlyList<IDocumentExporter> _exporters = exporters.ToArray();
    private readonly DocumentOperationGate _operations = operations ?? new DocumentOperationGate();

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
            return OperationResult.Failure<MerdProject>($"Unsupported import format: {extension}.");
        }

        try
        {
            return await _operations.RunAsync(async token =>
            {
                var project = await importer.ImportAsync(path, token).ConfigureAwait(true);
                var validationErrors = DomainRules.Validate(project);
                if (validationErrors.Count != 0)
                {
                    throw new InvalidDataException(
                        "The imported document is invalid:" + Environment.NewLine
                        + string.Join(Environment.NewLine, validationErrors));
                }
                session.Replace(project, null, true);
                return OperationResult.Success(project);
            }, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            errors?.Report(exception, $"import document '{path}'", notifyUser: false);
            return OperationResult.Failure<MerdProject>("Could not import the document.");
        }
    }

    public async Task<OperationResult> ExportAsync(string path, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path);
        var exporter = _exporters.FirstOrDefault(candidate =>
            candidate.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

        if (exporter is null)
        {
            return OperationResult.Failure($"Unsupported export format: {extension}.");
        }

        try
        {
            return await _operations.RunAsync(async token =>
            {
                var snapshot = ProjectSnapshot.Create(session.Project);
                var validationErrors = DomainRules.Validate(snapshot);
                if (validationErrors.Count != 0)
                {
                    throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
                }
                await DocumentExporterSafety.ExportAtomicallyAsync(
                    exporter,
                    snapshot,
                    path,
                    token).ConfigureAwait(true);
                return OperationResult.Success();
            }, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            errors?.Report(exception, $"export document '{path}'", notifyUser: false);
            return OperationResult.Failure("Could not export the document.");
        }
    }
}
