using MERD.Application.Abstractions;

namespace MERD.Extensibility.Contracts;


public interface IMerdPluginFormatAdapterRegistry
{
    IDocumentImporter CreateImporter(string pluginId, string adapterId);
    IDocumentExporter CreateExporter(string pluginId, string adapterId);
}
