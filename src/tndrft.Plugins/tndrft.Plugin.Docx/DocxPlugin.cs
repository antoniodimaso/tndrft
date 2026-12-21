using System.Collections.Immutable;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using tndrft.ImportExport.Contracts;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Docx;

public sealed class DocxPlugin : IPluginContributionProvider
{
    public void RegisterContributions(IPluginContributionRegistry registry)
        => registry.AddImporter(new PluginImporterContribution(
            "antoniodim.tndrft.docx.import",
            "Word document",
            () => new DocxFormatImporter(),
            200));
}

public sealed class DocxFormatImporter : IDocumentFormatImporter
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".docx"];

    public ValueTask<ExchangeDocument> ImportAsync(
        Stream input,
        DocumentFormatImportContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        using var document = WordprocessingDocument.Open(input, false);
        var body = document.MainDocumentPart?.Document?.Body
            ?? throw new InvalidDataException("The DOCX document has no body.");
        var roots = new List<ExchangeNode>();
        var pages = new List<ExchangeNode>();
        var blocks = new List<ExchangeBlock>();
        var sectionTitle = "Document";
        var pageTitle = "Page 1";

        void FlushPage()
        {
            if (blocks.Count == 0 && pages.Count != 0) return;
            pages.Add(new ExchangeNode(
                Guid.NewGuid(), pageTitle, ExchangeNodeKind.Page,
                new ExchangePage(blocks.ToImmutableArray())));
            blocks.Clear();
        }

        void FlushSection()
        {
            FlushPage();
            if (pages.Count == 0) return;
            roots.Add(new ExchangeNode(
                Guid.NewGuid(), sectionTitle, ExchangeNodeKind.Section,
                Children: pages.ToImmutableArray()));
            pages.Clear();
        }

        foreach (var paragraph in body.Elements<Paragraph>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = string.Concat(paragraph.Descendants<Text>().Select(item => item.Text));
            var style = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
            var role = GetRole(style);
            if (role == "Heading1" || role == "Title")
            {
                if (pages.Count != 0 || blocks.Count != 0) FlushSection();
                sectionTitle = string.IsNullOrWhiteSpace(text) ? "Section" : text.Trim();
                pageTitle = sectionTitle;
                continue;
            }
            if (role == "Heading2")
            {
                FlushPage();
                pageTitle = string.IsNullOrWhiteSpace(text) ? "Page" : text.Trim();
                continue;
            }
            blocks.Add(new ExchangeBlock(
                Guid.NewGuid(), ExchangeBlockKind.Paragraph,
                new ExchangeParagraph(role, new(), [
                    new ExchangeInlineRun(Guid.NewGuid(), text, new())])));
        }
        if (blocks.Count == 0 && pages.Count == 0)
            blocks.Add(new ExchangeBlock(Guid.NewGuid(), ExchangeBlockKind.Paragraph,
                new ExchangeParagraph("Normal", new(), [new(Guid.NewGuid(), "", new())])));
        FlushSection();
        return ValueTask.FromResult(ExchangeDocument.Create(
            string.IsNullOrWhiteSpace(context.File.FileName) ? "Imported DOCX" : context.File.FileName,
            roots));
    }

    private static string GetRole(string? style)
    {
        if (string.IsNullOrWhiteSpace(style)) return "Normal";
        if (style.Contains("Title", StringComparison.OrdinalIgnoreCase)) return "Title";
        if (style.Contains("Heading1", StringComparison.OrdinalIgnoreCase)
            || style.EndsWith('1')) return "Heading1";
        if (style.Contains("Heading2", StringComparison.OrdinalIgnoreCase)
            || style.EndsWith('2')) return "Heading2";
        return "Normal";
    }
}
