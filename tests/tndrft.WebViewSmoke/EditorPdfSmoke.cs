using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Services;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using tndrft.Infrastructure.Platform;
using tndrft.Infrastructure.Storage;
using tndrft.Kernel;

namespace tndrft.WebViewSmoke;

internal static class EditorPdfSmoke
{
    private const string NodeType = "printFixture";

    public static async Task VerifyAsync()
    {
        var root = Directory.CreateTempSubdirectory("editor-pdf-smoke-");
        try
        {
            var script = Path.Combine(root.FullName, "print-fixture.js");
            await File.WriteAllTextAsync(script, FixtureScript);
            var plugins = new PluginRegistry();
            plugins.RegisterCore(registry =>
            {
                registry.AddEditorExtension(new HostEditorExtensionContribution("smoke.print.editor", script));
                registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                    "smoke.print.fixture", NodeType, 1, NodeType,
                    block => new JsonObject { ["type"] = NodeType, ["attrs"] = block.Data.DeepClone() },
                    _ => throw new InvalidOperationException("The read-only fixture cannot be edited.")));
            });
            plugins.Seal();
            var locator = new EditorAssetLocator(new TestPaths(root.FullName), new SystemClock());
            var exporter = new EditorPdfExporter(
                token => locator.GetEditorUriAsync(EditorAssetLocator.DescribePlugins(plugins), token),
                () => null, new TiptapDocumentMapper(plugins), new AvaloniaApplicationDispatcher());
            var publisher = new AtomicDocumentExportPublisher();
            var output = Path.Combine(root.FullName, "print.pdf");
            await publisher.PublishAsync(exporter, CreateProject(), output);
            var contents = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(output));
            if (!contents.StartsWith("%PDF-", StringComparison.Ordinal))
                throw new InvalidDataException("The editor did not produce a PDF.");

            var boxes = Regex.Matches(contents, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]");
            if (boxes.Count != 2 || !MatchesDimensions(boxes[0], 210, 297) || !MatchesDimensions(boxes[1], 170, 210))
                throw new InvalidDataException("The PDF did not preserve the two page sizes in document order: "
                    + string.Join(", ", boxes.Select(box => box.Value)));

            var original = await File.ReadAllBytesAsync(output);
            try
            {
                await publisher.PublishAsync(exporter, CreateProject(reportError: true), output);
                throw new InvalidOperationException("The exporter accepted a plug-in that declared print failure.");
            }
            catch (InvalidDataException exception) when (exception.Message.Contains("could not render", StringComparison.Ordinal))
            {
                var retained = await File.ReadAllBytesAsync(output);
                if (!original.AsSpan().SequenceEqual(retained))
                    throw new InvalidDataException("An unsuccessful render replaced the previous PDF.");
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static bool MatchesDimensions(Match box, double widthMm, double heightMm)
        => Math.Abs(double.Parse(box.Groups[1].Value, CultureInfo.InvariantCulture) - widthMm * 72 / 25.4) < 2
            && Math.Abs(double.Parse(box.Groups[2].Value, CultureInfo.InvariantCulture) - heightMm * 72 / 25.4) < 2;

    private static DocumentProject CreateProject(bool reportError = false)
    {
        var image = ProjectAsset.Create("fixture.gif", "image/gif",
            Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7"));
        var project = DocumentProject.CreateNew("Print fixture");
        return project.WithDocument(project.Document.WithNodes([
            DocumentNode.Chapter("First chapter").WithChildren([Page("First page", 210, 297)]),
            DocumentNode.Chapter("Second chapter").WithChildren([Page("Second page", 170, 210)])
        ])).AddAsset(image);

        DocumentNode Page(string title, double width, double height)
            => DocumentNode.PageNode(title).WithPage(PageContent.Create([
                ParagraphBlock.FromText(title, ParagraphRole.Heading1),
                PluginBlock.Create(ContributionOwner.Core.Id, NodeType, 1, PluginPayload.FromJsonObject(
                    new JsonObject { ["assetId"] = image.Id.ToString("D"), ["reportError"] = reportError }), [image.Id])
            ], PageSettings.Create(widthMm: width, heightMm: height)));
    }

    private sealed record TestPaths(string ApplicationDataDirectory) : IAppPaths;

    private const string FixtureScript = """
        window.editorPlugins.push({
          pluginId: 'tndrft.core',
          createExtensions(sdk) {
            if (sdk.renderMode !== 'print') throw new Error('Expected the print render mode.');
            return [sdk.Node.create({
              name: 'printFixture',
              group: 'block',
              atom: true,
              addAttributes() { return { assetId: {}, reportError: {} }; },
              addNodeView() {
                return ({ node }) => {
                  const dom = document.createElement('section');
                  const equation = document.createElement('p');
                  const image = document.createElement('img');
                  const button = document.createElement('button');
                  const sketch = document.createElement('canvas');
                  sdk.katex.render('x^2 + y^2', equation);
                  image.src = sdk.getAssetSource(node.attrs.assetId) ?? '';
                  button.dataset.editorInteractive = '';
                  button.textContent = 'Edit fixture';
                  sketch.width = 100;
                  sketch.height = 32;
                  sketch.getContext('2d').fillRect(5, 5, 90, 20);
                  dom.append(equation, image, sketch, button);
                  if (node.attrs.reportError) dom.dataset.editorPrintError = '';
                  return { dom };
                };
              }
            })];
          }
        });
        """;
}
