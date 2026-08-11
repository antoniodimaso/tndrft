using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;
using MERD.ImportExport.Docx;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;

namespace MERD.Avalonia.Composition;

internal sealed class NativePluginFormatAdapters : IMerdPluginFormatAdapterRegistry
{
    private const string FormatsPluginId = "antoniodim.merd.formats";

    public IDocumentImporter CreateImporter(string pluginId, string adapterId)
    {
        ValidatePlugin(pluginId);
        return adapterId switch
        {
            "markdown" => new MarkdownImporter(),
            "docx" => new DocxImporter(),
            _ => throw new InvalidOperationException($"Unknown native importer adapter '{adapterId}'.")
        };
    }

    public IDocumentExporter CreateExporter(string pluginId, string adapterId)
    {
        ValidatePlugin(pluginId);
        return adapterId switch
        {
            "markdown" => new MarkdownExporter(),
            "pdf" => new PdfExporter(),
            _ => throw new InvalidOperationException($"Unknown native exporter adapter '{adapterId}'.")
        };
    }

    private static void ValidatePlugin(string pluginId)
    {
        if (!string.Equals(pluginId, FormatsPluginId, StringComparison.Ordinal))
            throw new InvalidOperationException($"Plug-in '{pluginId}' cannot use the native format adapters.");
    }
}
