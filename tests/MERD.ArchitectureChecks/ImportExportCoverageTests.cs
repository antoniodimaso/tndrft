using DocumentFormat.OpenXml.Packaging;
using System.Text.Json.Nodes;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.ImportExport.Contracts;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;
using MERD.Kernel;
using MERD.Plugin.Docx;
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
                    PluginInlineContent.Create("antoniodim.merd.math", "formula", 1,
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
                PluginBlock.Create("antoniodim.merd.math", "formula", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["latex"] = "a+b" })),
                PluginBlock.Create("antoniodim.merd.code", "code", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["text"] = "var x = 1;" })),
                PluginBlock.Create("antoniodim.merd.media", "image", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["assetId"] = image.Id, ["alt"] = "alt text" }),
                    [image.Id], PluginRecoveryRepresentation.Create("alt text", previewAssetId: image.Id)),
                PluginBlock.Create("antoniodim.merd.dictionary", "definition", 1,
                    PluginPayload.FromJsonObject(new JsonObject { ["term"] = "Term" }),
                    recoveryRepresentation: PluginRecoveryRepresentation.Create("Definition", "line one\nline two")),
                PluginBlock.Create("antoniodim.merd.media", "canvas", 1, PluginPayload.EmptyObject),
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
                    "antoniodim.merd.math", "formula",
                    RenderBlock: content => "$$\n" + PayloadValue(content, "latex") + "\n$$",
                    RenderInline: content => "$" + PayloadValue(content, "latex") + "$"),
                new MarkdownProjection(
                    "antoniodim.merd.dictionary", "definition",
                    RenderBlock: content => "> **" + PayloadValue(content, "term") + "**\n> " + content.Fallback?.PlainText),
                new MarkdownProjection(
                    "antoniodim.merd.media", "canvas",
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

    [Fact]
    public async Task PdfExporterRendersAllDomainBlockKindsAndPluginRecoveryRepresentations()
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
                        recoveryRepresentation: PluginRecoveryRepresentation.Create("Inline", "inline fallback")))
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
                    recoveryRepresentation: PluginRecoveryRepresentation.Create("Definition", "meaning")),
                PluginBlock.Create("antoniodim.merd.media", "canvas", 1, PluginPayload.EmptyObject),
                PluginBlock.Create("test.plugin", "preview", 1, PluginPayload.EmptyObject,
                    [preview.Id], PluginRecoveryRepresentation.Create("Preview", previewAssetId: preview.Id)),
                PluginBlock.Create("test.plugin", "fallback", 1, PluginPayload.EmptyObject,
                    recoveryRepresentation: PluginRecoveryRepresentation.Create("Fallback", "text"))
            };
            var page = PageContent.Create(blocks, PageSettings.Create(backgroundHex: "#FFFDFDFD"));
            var node = DocumentNode.PageNode("PDF page").WithPage(page);
            var created = DocumentProject.CreateNew("PDF coverage");
            var document = created.Document.WithNodes([DocumentNode.Chapter("Chapter").WithChildren([node])])
                .WithPluginStates([PluginDocumentState.Create("test.plugin", "state", 1, PluginPayload.EmptyObject)]);
            var project = created.WithDocument(document).AddAsset(image).AddAsset(preview);
            var exporter = new PdfExporter();
            var warnings = exporter.Analyze(DocumentSnapshot.Create(project));
            Assert.Contains(warnings, warning => warning.Code == "pdf.plugin-fallback");
            Assert.Contains(warnings, warning => warning.Code == "pdf.plugin-state");
            Assert.Contains(warnings, warning => warning.Code == "pdf.font-substitution");

            var path = Path.Combine(root, "complete.pdf");
            await exporter.ExportAsync(project, path);
            Assert.True(new FileInfo(path).Length > 1000);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task InlineMarkProjectionsPreserveExternalUrlsAndFallbackInternalTargets()
    {
        var root = CreateRoot();
        try
        {
            var external = PluginInlineMark.Create(
                Guid.NewGuid(),
                "test.plugin",
                "hyperlink",
                1,
                PluginPayload.FromJsonObject(new JsonObject { ["url"] = "https://example.test" }));
            var internalTargetId = Guid.NewGuid();
            var internalTarget = PluginInlineMark.Create(
                Guid.NewGuid(),
                "test.plugin",
                "hyperlink",
                1,
                PluginPayload.FromJsonObject(new JsonObject { ["pageNodeId"] = internalTargetId.ToString("D") }));
            var paragraph = ParagraphBlock.Create(
                ParagraphRole.Normal,
                ParagraphStyle.Default,
                [
                    InlineRun.Create(Guid.NewGuid(), "external", TextStyle.Default, marks: [external]),
                    InlineRun.Create(Guid.NewGuid(), " internal", TextStyle.Default, marks: [internalTarget])
                ]);
            var created = DocumentProject.CreateNew("Hyperlink projections");
            var page = DocumentNode.PageNode("Page").WithPage(PageContent.Create([paragraph]));
            var project = created.WithDocument(created.Document.WithNodes([page]));

            var markdownPath = Path.Combine(root, "hyperlinks.md");
            await new MarkdownExporter([
                new MarkdownProjection(
                    "test.plugin",
                    "hyperlink",
                    RenderMark: (mark, text) => mark.Payload["url"]?.GetValue<string>() is { } url
                        ? $"[{text}](<{url}>)"
                        : text)
            ]).ExportAsync(project, markdownPath);
            var markdown = await File.ReadAllTextAsync(markdownPath);
            Assert.Contains("[external](<https://example.test>)", markdown, StringComparison.Ordinal);
            Assert.Contains(" internal", markdown, StringComparison.Ordinal);
            Assert.DoesNotContain(internalTargetId.ToString("D"), markdown, StringComparison.Ordinal);

            var pdfMarkSeen = false;
            var pdfPath = Path.Combine(root, "hyperlinks.pdf");
            await new PdfExporter([
                new PdfProjection(
                    "test.plugin",
                    "hyperlink",
                    RenderMark: (mark, text) => mark.Payload["url"]?.GetValue<string>() is { } url
                        ? MarkPdfUrl(url, text, ref pdfMarkSeen)
                        : new PdfRenderFragment(PdfFragmentKind.Text, text))
            ]).ExportAsync(project, pdfPath);
            Assert.True(pdfMarkSeen);
            Assert.True(new FileInfo(pdfPath).Length > 1000);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static PdfRenderFragment MarkPdfUrl(string url, string text, ref bool seen)
    {
        seen = true;
        return new PdfRenderFragment(
            PdfFragmentKind.Text,
            text,
            Foreground: "#FF315F8F",
            Underlined: true,
            LinkUri: url);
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
        var path = Path.Combine(Path.GetTempPath(), $"merd-import-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
