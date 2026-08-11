using MERD.Application.Abstractions;

namespace MERD.Extensibility.Contracts;

/// <summary>Host-owned implementations for SDK-only import/export declarations.</summary>
public interface IMerdPluginFormatAdapterRegistry
{
    IDocumentImporter CreateImporter(string pluginId, string adapterId);
    IDocumentExporter CreateExporter(string pluginId, string adapterId);
}
