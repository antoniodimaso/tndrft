using System.Text;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Blocks;

namespace tndrft.ImportExport.PlainText;

public sealed class PlainTextExporter : IDocumentExporter
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".txt", ".text"];

    public Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var pages = project.Document.Traverse()
            .Where(node => node.IsPage && node.Page is not null)
            .Select(node => string.Join(
                Environment.NewLine,
                node.Page!.Blocks.SelectMany(ToLines)))
            .ToArray();
        var text = string.Join(Environment.NewLine + Environment.NewLine, pages);
        return File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
    }

    private static IEnumerable<string> ToLines(DocumentBlock block)
        => block switch
        {
            ParagraphBlock paragraph => [paragraph.PlainText],
            ListBlock list => list.Items.Select(item => string.Concat(item.Runs.Select(run =>
                run.PluginContent?.RecoveryRepresentation?.PlainText ?? run.Text))),
            PluginBlock plugin => [plugin.RecoveryRepresentation?.PlainText ?? plugin.RecoveryRepresentation?.Label ?? $"[{plugin.PluginId}:{plugin.TypeId}]"],
            _ => [string.Empty]
        };
}
