using MERD.Plugin.SDK;

namespace MERD.Plugin.Formats;

public sealed class FormatsPlugin : IPluginContributionProvider
{
    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddImporter(new PluginImporterContribution(
            "antoniodim.merd.formats.markdown.import", "Markdown", "markdown", 100));
        registry.AddImporter(new PluginImporterContribution(
            "antoniodim.merd.formats.docx.import", "Word document", "docx", 200));
        registry.AddExporter(new PluginExporterContribution(
            "antoniodim.merd.formats.markdown.export", "Markdown", ".md", "markdown", 100));
        registry.AddExporter(new PluginExporterContribution(
            "antoniodim.merd.formats.pdf.export", "PDF", ".pdf", "pdf", 200));
    }
}
