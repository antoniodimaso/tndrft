using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.ImportExport.Docx;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;

namespace MERD.Plugin.Formats;

public sealed class FormatsPlugin : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddImporter(new MerdImporterContribution(
            "antoniodim.merd.formats.markdown.import", "Markdown", _ => new MarkdownImporter(), 100));
        registry.AddImporter(new MerdImporterContribution(
            "antoniodim.merd.formats.docx.import", "Word document", _ => new DocxImporter(), 200));
        registry.AddExporter(new MerdExporterContribution(
            "antoniodim.merd.formats.markdown.export", "Markdown", ".md", _ => new MarkdownExporter(), 100));
        registry.AddExporter(new MerdExporterContribution(
            "antoniodim.merd.formats.pdf.export", "PDF", ".pdf", _ => new PdfExporter(), 200));
    }
}
