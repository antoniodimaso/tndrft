using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Registry;
using tndrft.Infrastructure.Storage;

namespace tndrft.Avalonia.Composition;

internal sealed record ImportExportComposition(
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
        return new ImportExportComposition(exporters, conversion);
    }

    private static List<IDocumentImporter> CreateImporters(
        IReadOnlyPluginRegistry plugins,
        IErrorHandler errors)
    {
        var result = new List<IDocumentImporter>();
        foreach (var registered in plugins.Importers)
        {
            try
            {
                result.Add(registered.Contribution.CreateImporter());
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
        foreach (var registered in plugins.Exporters)
        {
            try
            {
                result.Add(registered.Contribution.Id, registered.Contribution.CreateExporter());
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                errors.Report(exception, $"initialize exporter '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
        return result;
    }
}
