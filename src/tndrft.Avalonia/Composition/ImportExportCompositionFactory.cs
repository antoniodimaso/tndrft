using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Registry;
using tndrft.ImportExport.Markdown;
using tndrft.ImportExport.Pdf;
using tndrft.Infrastructure.Storage;

namespace tndrft.Avalonia.Composition;

internal sealed record ImportExportComposition(
    IReadOnlyList<IDocumentImporter> Importers,
    IReadOnlyDictionary<string, IDocumentExporter> Exporters,
    ImportExportCoordinator Conversion);

internal static class ImportExportCompositionFactory
{
    public static ImportExportComposition Create(
        IReadOnlyPluginRegistry plugins,
        IErrorHandler errors,
        DocumentSession session,
        DocumentOperationGate operations,
        IApplicationDispatcher dispatcher)
    {
        var importers = CreateImporters(plugins, errors);
        var exporters = CreateExporters(plugins, errors);
        var conversion = new ImportExportCoordinator(
            importers,
            exporters.Values,
            session,
            new AtomicDocumentExportPublisher(),
            errors,
            operations,
            dispatcher);
        return new ImportExportComposition(importers, exporters, conversion);
    }

    private static List<IDocumentImporter> CreateImporters(
        IReadOnlyPluginRegistry plugins,
        IErrorHandler errors)
    {
        var result = new List<IDocumentImporter>();
        var projections = plugins.MarkdownProjections.Select(item => item.Contribution.Projection).ToArray();
        var pdfProjections = plugins.PdfProjections.Select(item => item.Contribution.Projection).ToArray();
        foreach (var registered in plugins.Importers)
        {
            try
            {
                var importer = registered.Contribution.CreateImporter();
                result.Add(importer is MarkdownImporter ? new MarkdownImporter(projections) : importer);
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                errors.Report(exception, $"initialize importer '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
        return result;
    }

    private static Dictionary<string, IDocumentExporter> CreateExporters(
        IReadOnlyPluginRegistry plugins,
        IErrorHandler errors)
    {
        var result = new Dictionary<string, IDocumentExporter>(StringComparer.Ordinal);
        var projections = plugins.MarkdownProjections.Select(item => item.Contribution.Projection).ToArray();
        var pdfProjections = plugins.PdfProjections.Select(item => item.Contribution.Projection).ToArray();
        foreach (var registered in plugins.Exporters)
        {
            try
            {
                var exporter = registered.Contribution.CreateExporter();
                result.Add(registered.Contribution.Id,
                    exporter is MarkdownExporter ? new MarkdownExporter(projections)
                    : exporter is PdfExporter ? new PdfExporter(pdfProjections) : exporter);
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                errors.Report(exception, $"initialize exporter '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
        return result;
    }
}
