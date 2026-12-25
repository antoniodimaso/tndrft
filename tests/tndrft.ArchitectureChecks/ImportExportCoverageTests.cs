using DocumentFormat.OpenXml.Packaging;
using QuestPDF.Fluent;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using tndrft.Application.Results;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.ImportExport.Contracts;
using tndrft.ImportExport.Markdown;
using tndrft.ImportExport.Pdf;
using tndrft.Kernel;
using tndrft.Plugin.Docx;
using Xunit;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace tndrft.ArchitectureChecks;

public sealed class ImportExportCoverageTests
{
    [Fact]
    public void PdfAssemblyKeepsOrderedPageSizesAndRejectsAnEmptyDocument()
    {
        var root = CreateRoot();
        try
        {
            var first = Path.Combine(root, "first.pdf");
            var second = Path.Combine(root, "second.pdf");
            var output = Path.Combine(root, "combined.pdf");
            QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
            WriteBlankPage(first, 200, 300);
            WriteBlankPage(second, 320, 410);

            Assert.Throws<InvalidDataException>(() => PdfPageAssembler.Merge([], output, CancellationToken.None));
            Assert.False(File.Exists(output));

            PdfPageAssembler.Merge([first, second], output, CancellationToken.None);

            var pdf = Encoding.Latin1.GetString(File.ReadAllBytes(output));
            var pages = Regex.Matches(pdf, @"/MediaBox\s*\[\s*0\s+0\s+(\d+)\s+(\d+)\s*\]");
            Assert.Equal(["200x300", "320x410"], pages.Select(page => $"{page.Groups[1].Value}x{page.Groups[2].Value}"));
        }
        finally { Directory.Delete(root, recursive: true); }

        static void WriteBlankPage(string path, float width, float height)
            => Document.Create(document => document.Page(page => page.Size(width, height))).GeneratePdf(path);
    }

    [Fact]
    public async Task MarkdownImporterHandlesStructuralAndInlineConstructs()
    {
        var root = CreateRoot();
        var path = Path.Combine(root, "complete.md");
        await File.WriteAllBytesAsync(Path.Combine(root, "image.png"), [1, 2, 3, 4]);
        await File.WriteAllTextAsync(path, """
            # Chapter
            ## Section
            Paragraph with **bold**, *italic*, ~~strike~~, `code`, [link](https://example.test) and $x^2$.

            > quoted text

            - first
            - second

            1. ordered
            2. list

            ```csharp
            var value = 42;
            ```

            $$
            x + y
            $$

            ---

            ![sample](image.png "caption")
            """);
        try
        {
            var project = await new MarkdownImporter().ImportAsync(path);
            var blocks = project.Document.Traverse().Where(node => node.IsPage)
                .SelectMany(node => node.Page!.Blocks).ToArray();
            Assert.Contains(blocks, block => block is ParagraphBlock paragraph && paragraph.PlainText.Contains("Paragraph", StringComparison.Ordinal));
            Assert.Contains(blocks, block => block is ListBlock);
            Assert.Contains(blocks, block => block.Kind == BlockKind.HorizontalRule);
            Assert.Contains(blocks, block => block is ParagraphBlock paragraph
                && paragraph.PlainText.Contains("x + y", StringComparison.Ordinal));
            Assert.Single(project.Assets);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task DocxPluginProducesValidatedExchangeDto()
    {
        var root = CreateRoot();
        var path = Path.Combine(root, "formatted.docx");
        try
        {
            using (var package = WordprocessingDocument.Create(path, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
            {
                var main = package.AddMainDocumentPart();
                main.Document = new W.Document(new W.Body(
                    Heading("Heading1", "Chapter"),
                    Heading("Titolo2", "Section"),
                    Heading("Heading3", "Subheading"),
                    new W.Paragraph(new W.Run(new W.Text("formatted text")))));
                main.Document.Save();
            }

            await using var input = File.OpenRead(path);
            var exchange = await new DocxFormatImporter().ImportAsync(
                input,
                new DocumentFormatImportContext(
                    new DocumentFormatFileMetadata("formatted.docx", ".docx", null, input.Length),
                    new NoopAssetSink(), new(), CancellationToken.None));
            Assert.Contains(exchange.Nodes, node => node.Children.Any(child => child.Title == "Chapter"));
            var paragraphs = exchange.Nodes.SelectMany(FlattenNodes)
                .Where(node => node.Page is not null)
                .SelectMany(node => node.Page!.Blocks)
                .ToArray();
            Assert.Contains(paragraphs, paragraph => paragraph.Paragraph?.Runs.Any(run => run.Text.Contains("formatted", StringComparison.Ordinal)) == true);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task ImportersRejectCancellationAndInvalidContainers()
    {
        var root = CreateRoot();
        try
        {
            var invalid = Path.Combine(root, "invalid.docx");
            await File.WriteAllTextAsync(invalid, "not a zip");
            var importer = new DocxFormatImporter();
            await using (var input = File.OpenRead(invalid))
            {
                await Assert.ThrowsAnyAsync<Exception>(() => importer.ImportAsync(
                    input,
                    new DocumentFormatImportContext(
                        new DocumentFormatFileMetadata("invalid.docx", ".docx", null, input.Length),
                        new NoopAssetSink(), new(), CancellationToken.None)).AsTask());
            }
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await using (var input = File.OpenRead(invalid))
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importer.ImportAsync(
                    input,
                    new DocumentFormatImportContext(
                        new DocumentFormatFileMetadata("invalid.docx", ".docx", null, input.Length),
                        new NoopAssetSink(), new(), cancelled.Token), cancelled.Token).AsTask());
            }

            var missingImage = Path.Combine(root, "missing-image.md");
            await File.WriteAllTextAsync(missingImage, "![missing](missing.png)");
            var missingProject = await new MarkdownImporter().ImportAsync(missingImage);
            Assert.Contains(missingProject.Document.Traverse().Where(node => node.IsPage)
                    .SelectMany(node => node.Page!.Blocks).OfType<ParagraphBlock>(),
                paragraph => paragraph.PlainText.Contains("Image not found", StringComparison.Ordinal));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task MarkdownExporterCoversEveryFallbackAndArtifactBranch()
    {
        var root = CreateRoot();
        try
        {
            var image = ProjectAsset.Create("image.PNG", "image/png", [1, 2, 3]);
            var preview = ProjectAsset.Create("preview.jpg", "image/jpeg", [4, 5, 6]);
            var styledRuns = new[]
            {
                InlineRun.FromText("bold", TextStyle.Default.WithBold(true)),
                InlineRun.FromText(" italic", TextStyle.Default.WithItalic(true)),
                InlineRun.FromText(" strike", TextStyle.Default.WithStrikethrough(true)),
                InlineRun.FromText(" code", TextStyle.Default.WithCode(true)),
                InlineRun.Create(Guid.NewGuid(), string.Empty, TextStyle.Default,
                    PluginInlineContent.Create("antoniodim.tndrft.math", "formula", 1,
                        PluginPayload.FromJsonObject(new JsonObject { ["latex"] = "x$y" }))),
                InlineRun.Create(Guid.NewGuid(), string.Empty, TextStyle.Default,
                    PluginInlineContent.Create("test.plugin", "inline", 1, PluginPayload.EmptyObject,
                        recoveryRepresentation: PluginRecoveryRepresentation.Create("Inline", "fallback")))
            };
            var blocks = new List<DocumentBlock>
            {
                ParagraphBlock.Create(ParagraphRole.Title, ParagraphStyle.Default, styledRuns),
                ParagraphBlock.FromText("heading", ParagraphRole.Heading1),
                ParagraphBlock.FromText("subheading", ParagraphRole.Heading2),
                ParagraphBlock.FromText("minor", ParagraphRole.Heading3),
                ParagraphBlock.FromText("quote", ParagraphRole.Quote),
                ListBlock.Create(true, 3, [ListItemContent.Create(ParagraphStyle.Default, [InlineRun.FromText("ordered")])]),
                ListBlock.Create(false, 1, [ListItemContent.Create(ParagraphStyle.Default, [InlineRun.FromText("bullet")])]),
                HorizontalRuleBlock.Create(),
                PluginBlock.Create("antoniodim.tndrft.math", "formula", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["latex"] = "a+b" })),
                PluginBlock.Create("antoniodim.tndrft.code", "code", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["text"] = "var x = 1;" })),
                PluginBlock.Create("antoniodim.tndrft.media", "image", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["assetId"] = image.Id, ["alt"] = "alt text" }),
                    [image.Id], PluginRecoveryRepresentation.Create("alt text", previewAssetId: image.Id)),
                PluginBlock.Create("antoniodim.tndrft.dictionary", "definition", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["term"] = "Term" }),
                    recoveryRepresentation: PluginRecoveryRepresentation.Create("Definition", "line one\nline two")),
                PluginBlock.Create("antoniodim.tndrft.media", "canvas", 1, PluginPayload.EmptyObject),
                PluginBlock.Create("test.plugin", "preview", 1, PluginPayload.EmptyObject,
                    [preview.Id], PluginRecoveryRepresentation.Create("Preview", previewAssetId: preview.Id)),
                PluginBlock.Create("test.plugin", "text", 1, PluginPayload.EmptyObject,
                    recoveryRepresentation: PluginRecoveryRepresentation.Create("Text", "plain fallback")),
                PluginBlock.Create("test.plugin", "opaque", 1, PluginPayload.EmptyObject)
            };
            var page = PageContent.Create(blocks);
            var pageNode = DocumentNode.PageNode("Page").WithPage(page);
            var chapter = DocumentNode.Chapter("Chapter").WithChildren([pageNode]);
            var created = DocumentProject.CreateNew("Export branches");
            var project = created.WithDocument(created.Document.WithNodes([chapter]))
                .AddAsset(image).AddAsset(preview);
            var path = Path.Combine(root, "complete.md");

            string? PayloadValue(ExchangePluginContent content, string key)
                => content.Payload[key]?.GetValue<string>();

            var projections = new[]
            {
                new MarkdownProjection(
                    "antoniodim.tndrft.math", "formula",
                    RenderBlock: content => "$$\n" + PayloadValue(content, "latex") + "\n$$",
                    RenderInline: content => "$" + PayloadValue(content, "latex") + "$"),
                new MarkdownProjection(
                    "antoniodim.tndrft.dictionary", "definition",
                    RenderBlock: content => "> **" + PayloadValue(content, "term") + "**\n> " + content.Fallback?.PlainText),
                new MarkdownProjection(
                    "antoniodim.tndrft.media", "canvas",
                    RenderBlock: _ => "[Drawing cannot be represented in Markdown]")
            };
            await new MarkdownExporter(projections).ExportAsync(project, path);

            var markdown = await File.ReadAllTextAsync(path);
            Assert.Contains("$x$y$", markdown, StringComparison.Ordinal);
            Assert.Contains("![alt text]", markdown, StringComparison.Ordinal);
            Assert.Contains("**Term**", markdown, StringComparison.Ordinal);
            Assert.Contains("Drawing cannot be represented", markdown, StringComparison.Ordinal);
            Assert.Contains("plain fallback", markdown, StringComparison.Ordinal);
            Assert.Contains("Plug-in content", markdown, StringComparison.Ordinal);
            Assert.Contains("opaque", markdown, StringComparison.Ordinal);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "complete_assets")).Length);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static IEnumerable<ExchangeNode> FlattenNodes(ExchangeNode node)
    {
        yield return node;
        foreach (var child in (node.Children.IsDefault ? [] : node.Children).SelectMany(FlattenNodes)) yield return child;
    }

    private sealed class NoopAssetSink : IDocumentFormatAssetSink
    {
        public ValueTask<ExchangeAsset> AddAsync(
            string fileName,
            string mediaType,
            Stream content,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The DOCX fixture does not contain assets.");
    }

    private static W.Paragraph Heading(string style, string text)
        => new(
            new W.ParagraphProperties(new W.ParagraphStyleId { Val = style }),
            new W.Run(new W.Text(text)));

    private static string CreateRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tndrft-import-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
