using System.Text.Json.Nodes;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Avalonia.Editor;
using tndrft.Domain.Blocks;
using tndrft.Domain.Styling;
using tndrft.Extensibility.Registry;
using tndrft.Infrastructure.Storage;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class FormattingPersistenceTests
{
    [Fact]
    public void ParagraphPresetsRoundTripWithoutDefaultInlineOverrides()
    {
        var roles = new[]
        {
            ParagraphRole.Normal,
            ParagraphRole.Title,
            ParagraphRole.Heading1,
            ParagraphRole.Heading2,
            ParagraphRole.Heading3,
            ParagraphRole.Quote,
            ParagraphRole.Caption
        };
        var page = tndrft.Domain.Documents.PageContent.Create(
            roles.Select(role => ParagraphBlock.FromText(role.ToString(), role)));
        var mapper = new TiptapDocumentMapper(new PluginRegistry());

        var document = mapper.ToTiptapDocument(page);
        var nodes = Assert.IsType<JsonArray>(document["content"]);
        Assert.Equal(roles.Length, nodes.Count);
        foreach (var node in nodes.OfType<JsonObject>())
        {
            var attributes = Assert.IsType<JsonObject>(node["attrs"]);
            Assert.False(attributes.ContainsKey("textAlign"));
            var text = Assert.IsType<JsonObject>(Assert.IsType<JsonArray>(node["content"])[0]);
            Assert.Null(text["marks"]);
        }

        var restored = mapper.ApplyTiptapDocument(
            document,
            tndrft.Domain.Documents.PageContent.Create([ParagraphBlock.FromText("replacement")]));
        Assert.Equal(roles, restored.Blocks.Cast<ParagraphBlock>().Select(block => block.Role));
        Assert.All(restored.Blocks.Cast<ParagraphBlock>(), block =>
        {
            var style = Assert.Single(block.Runs).Style;
            Assert.Equal(TextStyle.DefaultFontFamily, style.FontFamily);
            Assert.Equal(TextStyle.DefaultFontSizePt, style.FontSizePt);
            Assert.Equal("#FF000000", style.ForegroundHex);
        });
    }

    [Fact]
    public async Task CustomInlineFormattingSurvivesEditorAndPackageRoundTrips()
    {
        var custom = TextStyle.Create(
            "Cambria", 16, "#FF123456", "#FFABCDEF",
            bold: true, italic: true, underline: true, strikethrough: true);
        var paragraph = ParagraphBlock.Create(
            ParagraphRole.Heading2,
            ParagraphStyle.Create(ParagraphAlignment.Right),
            [InlineRun.FromText("Custom", custom)]);
        var mapper = new TiptapDocumentMapper(new PluginRegistry());
        var editorNode = mapper.ToNode(paragraph);
        var text = Assert.IsType<JsonObject>(Assert.IsType<JsonArray>(editorNode["content"])[0]);
        var marks = Assert.IsType<JsonArray>(text["marks"]);
        var textStyle = Assert.Single(marks.OfType<JsonObject>(), mark =>
            mark["type"]?.GetValue<string>() == "textStyle");
        var textAttributes = Assert.IsType<JsonObject>(textStyle["attrs"]);
        Assert.Equal("Cambria", textAttributes["fontFamily"]?.GetValue<string>());
        Assert.Equal(16, textAttributes["fontSize"]?.GetValue<double>());
        Assert.Equal("#123456", textAttributes["color"]?.GetValue<string>());

        var editorPage = mapper.ApplyTiptapDocument(
            new JsonObject { ["type"] = "doc", ["content"] = new JsonArray(editorNode) },
            tndrft.Domain.Documents.PageContent.Create([ParagraphBlock.FromText("replacement")]));
        AssertFormatting(Assert.Single(Assert.IsType<ParagraphBlock>(Assert.Single(editorPage.Blocks)).Runs));

        var session = new DocumentSession();
        var sourcePage = session.Snapshot.Document.FindFirstPage()!.Page!;
        Assert.True((await session.ExecuteAsync(new ReplacePageContentCommand(
            sourcePage.Id, sourcePage.WithBlocks([paragraph])))).Succeeded);
        var path = Path.Combine(Path.GetTempPath(), $"tndrft-formatting-{Guid.NewGuid():N}.tndrft");
        try
        {
            var repository = new ProjectPackageRepository();
            await repository.SaveAsync(path, session.CreatePersistenceProjection());
            var loaded = await repository.LoadAsync(path);
            var loadedParagraph = Assert.IsType<ParagraphBlock>(
                Assert.Single(loaded.Document.FindFirstPage()!.Page!.Blocks));
            Assert.Equal(ParagraphRole.Heading2, loadedParagraph.Role);
            Assert.Equal(ParagraphAlignment.Right, loadedParagraph.Style.Alignment);
            AssertFormatting(Assert.Single(loadedParagraph.Runs));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void AssertFormatting(InlineRun run)
    {
        Assert.Equal("Cambria", run.Style.FontFamily);
        Assert.Equal(16, run.Style.FontSizePt);
        Assert.Equal("#FF123456", run.Style.ForegroundHex);
        Assert.Equal("#FFABCDEF", run.Style.HighlightHex);
        Assert.True(run.Style.Bold);
        Assert.True(run.Style.Italic);
        Assert.True(run.Style.Underline);
        Assert.True(run.Style.Strikethrough);
    }
}
