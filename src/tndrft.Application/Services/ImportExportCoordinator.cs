using System.Collections.Immutable;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Domain;
using tndrft.Domain.Validation;

namespace tndrft.Application.Services;

public sealed class ImportExportCoordinator(
    IEnumerable<IDocumentImporter> importers,
    IEnumerable<IDocumentExporter> exporters,
    DocumentSession session,
    IDocumentExportPublisher exportPublisher,
    IErrorHandler? errors = null,
    DocumentOperationGate? operations = null,
    IApplicationDispatcher? dispatcher = null)
{
    private readonly IReadOnlyList<IDocumentImporter> _importers = importers.ToArray();
    private readonly IReadOnlyList<IDocumentExporter> _exporters = exporters.ToArray();
    private readonly DocumentOperationGate _operations = operations ?? new DocumentOperationGate();
    private readonly IApplicationDispatcher _dispatcher = dispatcher ?? InlineApplicationDispatcher.Instance;

    private readonly IDocumentExportPublisher _exportPublisher = exportPublisher
        ?? throw new ArgumentNullException(nameof(exportPublisher));

    public IReadOnlyList<string> ImportExtensions => SupportedExtensions(_importers.SelectMany(importer => importer.SupportedExtensions));
    public IReadOnlyList<string> ExportExtensions => SupportedExtensions(_exporters.SelectMany(exporter => exporter.SupportedExtensions));

    private static string[] SupportedExtensions(IEnumerable<string> extensions)
        => extensions
            .Where(extension => !string.IsNullOrWhiteSpace(extension))
            .Select(extension => extension.StartsWith('.') ? extension : $".{extension}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(extension => extension, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public async Task<OperationResult<DocumentProject>> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path);
        var importer = _importers.FirstOrDefault(candidate =>
            candidate.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));

        if (importer is null)
        {
            return OperationResult.Failure<DocumentProject>($"Unsupported import format: {extension}.");
        }

        try
        {
            return await _operations.RunAsync(async token =>
            {
                var project = importer is IBackgroundDocumentConverter
                    ? await Task.Run(() => importer.ImportAsync(path, token), token).ConfigureAwait(false)
                    : await importer.ImportAsync(path, token).ConfigureAwait(false);
                var validationErrors = DomainRules.Validate(project);
                if (validationErrors.Count != 0)
                {
                    throw new InvalidDataException(
                        "The imported document is invalid:" + Environment.NewLine
                        + string.Join(Environment.NewLine, validationErrors));
                }
                await _dispatcher.InvokeAsync(
                    () => session.LoadDocumentAsync(project, null, true, token),
                    token).ConfigureAwait(false);
                return OperationResult.Success(project);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            errors?.Report(exception, $"import document '{Path.GetFileName(path)}'", notifyUser: false);
            return OperationResult.Failure<DocumentProject>("Could not import the document.");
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

        return await ExportAsync(exporter, path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PreparedDocumentExport> PrepareExportAsync(
        IDocumentExporter exporter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        var snapshot = await _dispatcher.InvokeAsync(() => session.Snapshot, cancellationToken).ConfigureAwait(false);
        var warnings = exporter is IDocumentExportAnalyzer analyzer
            ? analyzer.Analyze(snapshot).ToImmutableArray()
            : ImmutableArray<DocumentExportWarning>.Empty;
        return new PreparedDocumentExport(exporter, snapshot, warnings);
    }

    public async Task<OperationResult> ExportAsync(
        IDocumentExporter exporter,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var export = await PrepareExportAsync(exporter, cancellationToken).ConfigureAwait(false);
        if (!export.Warnings.IsEmpty)
        {
            var message = "Export requires confirmation of the following limitations: "
                + string.Join(" ", export.Warnings.Select(warning => warning.Message));
            return OperationResult.Failure(message, new OperationError(
                "document.export-confirmation-required", message, "prepare export", nameof(ImportExportCoordinator),
                DocumentId: export.Snapshot.DocumentId, Severity: OperationErrorSeverity.Warning));
        }

        return await ExportAsync(export, path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult> ExportAsync(
        PreparedDocumentExport export,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            return await _operations.RunAsync(async token =>
            {
                var exporter = export.Exporter;
                var snapshot = export.Snapshot.MaterializeForPersistence();
                var validationErrors = DomainRules.Validate(snapshot);
                if (validationErrors.Count != 0)
                {
                    throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
                }
                if (exporter is IBackgroundDocumentConverter)
                {
                    await Task.Run(
                        () => _exportPublisher.PublishAsync(exporter, snapshot, path, token),
                        token).ConfigureAwait(false);
                }
                else
                {
                    await _exportPublisher.PublishAsync(exporter, snapshot, path, token).ConfigureAwait(false);
                }
                return OperationResult.Success();
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            errors?.Report(exception, $"export document '{Path.GetFileName(path)}'", notifyUser: false);
            return OperationResult.Failure("Could not export the document.");
        }
    }
}
