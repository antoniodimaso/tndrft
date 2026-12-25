using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Domain;
using tndrft.ImportExport.Pdf;

namespace tndrft.Avalonia.Editor;

internal sealed class EditorPdfExporter(
    Func<CancellationToken, Task<Uri>> getEditorUri,
    Func<JsonObject?> getTheme,
    TiptapDocumentMapper mapper,
    IApplicationDispatcher dispatcher) : IDocumentExporter, IDocumentExportAnalyzer
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".pdf"];

    public IReadOnlyList<DocumentExportWarning> Analyze(DocumentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.Document.PluginStates.IsEmpty ? [] :
            [new("pdf.workspace-state", "The PDF contains the notes pages. Attached viewer documents and plug-in workspace state are not included.")];
    }

    public async Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var editorUri = await getEditorUri(cancellationToken).ConfigureAwait(false);
        var directory = Directory.CreateTempSubdirectory("document-print-");
        try
        {
            var pages = await dispatcher.InvokeAsync(async () =>
            {
                using var session = new EditorPrintSession(editorUri, mapper);
                await session.InitializeAsync(getTheme(), cancellationToken);
                var output = new List<string>();
                foreach (var node in project.Document.Traverse())
                {
                    if (node.Page is not { } page) continue;
                    var target = Path.Combine(directory.FullName, $"{page.Id:N}.pdf");
                    await session.PrintAsync(page, project.Assets, target, cancellationToken);
                    output.Add(target);
                }
                return output;
            }, cancellationToken).ConfigureAwait(false);
            await Task.Run(() => PdfPageAssembler.Merge(pages, path, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
