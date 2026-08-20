using DocumentFormat.OpenXml.Packaging;
using System.Text.Json.Nodes;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.ImportExport.Docx;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;
using Xunit;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace MERD.ArchitectureChecks;

public sealed class ImportExportCoverageTests
{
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
            Assert.True(blocks.Count(block => block.Kind == BlockKind.Plugin) >= 2);
            Assert.Single(project.Assets);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task DocxImporterMapsHeadingsFormattingAndTables()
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
                    new W.Paragraph(
                        new W.ParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }),
                        new W.Run(
                            new W.RunProperties(
                                new W.RunFonts { Ascii = "Inter" },
                                new W.FontSize { Val = "28" },
                                new W.Color { Val = "112233" },
                                new W.Bold(), new W.Italic(),
                                new W.Underline { Val = W.UnderlineValues.Single },
                                new W.Strike()),
                            new W.Text("formatted"), new W.TabChar(), new W.Text("text"), new W.Break())),
                    new W.Table(
                        new W.TableRow(
                            new W.TableCell(new W.Paragraph(new W.Run(new W.Text("A")))),
                            new W.TableCell(new W.Paragraph(new W.Run(new W.Text("B"))))))));
                main.Document.Save();
            }

            var project = await new DocxImporter().ImportAsync(path);
            Assert.Contains(project.Document.Traverse(), node => node.Title == "Chapter");
            Assert.Contains(project.Document.Traverse(), node => node.Title == "Section");
            var paragraphs = project.Document.Traverse().Where(node => node.IsPage)
                .SelectMany(node => node.Page!.Blocks).OfType<ParagraphBlock>().ToArray();
            Assert.Contains(paragraphs, paragraph => paragraph.PlainText.Contains("formatted", StringComparison.Ordinal));
            Assert.Contains(paragraphs, paragraph => paragraph.PlainText == "A\tB");
            var formatted = paragraphs.Single(paragraph => paragraph.PlainText.Contains("formatted", StringComparison.Ordinal));
            Assert.True(formatted.Runs[0].Style.Bold);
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
            await Assert.ThrowsAsync<InvalidDataException>(() => new DocxImporter().ImportAsync(invalid));
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => new DocxImporter().ImportAsync(invalid, cancelled.Token));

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
                    PluginInlineContent.Create("antoniodim.merd.math", "formula", 1,
                        PluginPayload.FromJsonObject(new JsonObject { ["latex"] = "x$y" }))),
                InlineRun.Create(Guid.NewGuid(), string.Empty, TextStyle.Default,
                    PluginInlineContent.Create("test.plugin", "inline", 1, PluginPayload.EmptyObject,
                        fallback: PluginContentFallback.Create("Inline", "fallback")))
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
                PluginBlock.Create("antoniodim.merd.math", "formula", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["latex"] = "a+b" })),
                PluginBlock.Create("antoniodim.merd.code", "code", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["text"] = "var x = 1;" })),
                PluginBlock.Create("antoniodim.merd.media", "image", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["assetId"] = image.Id, ["alt"] = "alt text" }),
                    [image.Id]),
                PluginBlock.Create("antoniodim.merd.dictionary", "definition", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["term"] = "Term" }),
                    fallback: PluginContentFallback.Create("Definition", "line one\nline two")),
                PluginBlock.Create("antoniodim.merd.media", "canvas", 1, PluginPayload.EmptyObject),
                PluginBlock.Create("test.plugin", "preview", 1, PluginPayload.EmptyObject,
                    [preview.Id], PluginContentFallback.Create("Preview", previewAssetId: preview.Id)),
                PluginBlock.Create("test.plugin", "text", 1, PluginPayload.EmptyObject,
                    fallback: PluginContentFallback.Create("Text", "plain fallback")),
                PluginBlock.Create("test.plugin", "opaque", 1, PluginPayload.EmptyObject)
            };
            var page = PageContent.Create(blocks);
            var pageNode = DocumentNode.PageNode("Page").WithPage(page);
            var chapter = DocumentNode.Chapter("Chapter").WithChildren([pageNode]);
            var created = MerdProject.CreateNew("Export branches");
            var project = created.WithDocument(created.Document.WithNodes([chapter]))
                .AddAsset(image).AddAsset(preview);
            var path = Path.Combine(root, "complete.md");

            await new MarkdownExporter().ExportAsync(project, path);

            var markdown = await File.ReadAllTextAsync(path);
            Assert.Contains("$x\\$y$", markdown, StringComparison.Ordinal);
            Assert.Contains("![alt text]", markdown, StringComparison.Ordinal);
            Assert.Contains("**Term**", markdown, StringComparison.Ordinal);
            Assert.Contains("drawing cannot be represented", markdown, StringComparison.Ordinal);
            Assert.Contains("plain fallback", markdown, StringComparison.Ordinal);
            Assert.Contains("Plug-in content", markdown, StringComparison.Ordinal);
            Assert.Contains("opaque", markdown, StringComparison.Ordinal);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "complete_assets")).Length);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task PdfExporterRendersAllDomainBlockKindsAndPluginFallbacks()
    {
        var root = CreateRoot();
        try
        {
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            var image = ProjectAsset.Create("image.png", "image/png", png);
            var preview = ProjectAsset.Create("preview.png", "image/png", png);
            var styled = TextStyle.Create(bold: true, italic: true, underline: true, strikethrough: true);
            var runs = new[]
            {
                InlineRun.FromText("styled", styled),
                InlineRun.Create(Guid.NewGuid(), "", TextStyle.Default,
                    PluginInlineContent.Create("antoniodim.merd.math", "formula", 1,
                        PluginPayload.FromJsonObject(new JsonObject { ["latex"] = "x" }))),
                InlineRun.Create(Guid.NewGuid(), "", TextStyle.Default,
                    PluginInlineContent.Create("test.plugin", "inline", 1, PluginPayload.EmptyObject,
                        fallback: PluginContentFallback.Create("Inline", "inline fallback")))
            };
            var blocks = new DocumentBlock[]
            {
                ParagraphBlock.Create(ParagraphRole.Normal, ParagraphStyle.Create(ParagraphAlignment.Center), runs),
                ParagraphBlock.Create(ParagraphRole.Normal, ParagraphStyle.Create(ParagraphAlignment.Right), [InlineRun.FromText("right")]),
                ListBlock.Create(true, 2, [ListItemContent.Create(ParagraphStyle.Default, [InlineRun.FromText("item")])]),
                ListBlock.Create(false, 1, [ListItemContent.Create(ParagraphStyle.Default, [InlineRun.FromText("bullet")])]),
                HorizontalRuleBlock.Create(2, "#FF112233"),
                PluginBlock.Create("antoniodim.merd.math", "formula", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["latex"] = "a+b" })),
                PluginBlock.Create("antoniodim.merd.media", "image", 1,
                    PluginPayload.FromJsonObject(new JsonObject
                    {
                        ["assetId"] = image.Id,
                        ["caption"] = "caption"
                    }), [image.Id]),
                PluginBlock.Create("antoniodim.merd.code", "code", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["text"] = "code" })),
                PluginBlock.Create("antoniodim.merd.dictionary", "definition", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["term"] = "Term" }),
                    fallback: PluginContentFallback.Create("Definition", "meaning")),
                PluginBlock.Create("antoniodim.merd.media", "canvas", 1, PluginPayload.EmptyObject),
                PluginBlock.Create("test.plugin", "preview", 1, PluginPayload.EmptyObject,
                    [preview.Id], PluginContentFallback.Create("Preview", previewAssetId: preview.Id)),
                PluginBlock.Create("test.plugin", "fallback", 1, PluginPayload.EmptyObject,
                    fallback: PluginContentFallback.Create("Fallback", "text"))
            };
            var page = PageContent.Create(blocks, PageSettings.Create(backgroundHex: "#FFFDFDFD"));
            var node = DocumentNode.PageNode("PDF page").WithPage(page);
            var created = MerdProject.CreateNew("PDF coverage");
            var document = created.Document.WithNodes([DocumentNode.Chapter("Chapter").WithChildren([node])])
                .WithPluginStates([PluginDocumentState.Create("test.plugin", "state", 1, PluginPayload.EmptyObject)]);
            var project = created.WithDocument(document).AddAsset(image).AddAsset(preview);
            var exporter = new PdfExporter();
            var warnings = exporter.Analyze(DocumentSnapshot.Create(project));
            Assert.Contains(warnings, warning => warning.Code == "pdf.math-source");
            Assert.Contains(warnings, warning => warning.Code == "pdf.plugin-fallback");
            Assert.Contains(warnings, warning => warning.Code == "pdf.plugin-state");
            Assert.Contains(warnings, warning => warning.Code == "pdf.font-substitution");

            var path = Path.Combine(root, "complete.pdf");
            await exporter.ExportAsync(project, path);
            Assert.True(new FileInfo(path).Length > 1000);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static W.Paragraph Heading(string style, string text)
        => new(
            new W.ParagraphProperties(new W.ParagraphStyleId { Val = style }),
            new W.Run(new W.Text(text)));

    private static string CreateRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"merd-import-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
