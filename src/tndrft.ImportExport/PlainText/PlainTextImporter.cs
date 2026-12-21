using System.Text;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;

namespace tndrft.ImportExport.PlainText;

public sealed class PlainTextImporter : IDocumentImporter
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".txt", ".text"];

    public async Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var text = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        var lines = SplitLines(text);
        var blocks = lines.Select(line => (DocumentBlock)ParagraphBlock.FromText(line)).ToArray();
        if (blocks.Length == 0) blocks = [ParagraphBlock.FromText(string.Empty)];

        var page = DocumentNode.PageNode("Page 1").WithPage(PageContent.Create(blocks));
        var chapter = DocumentNode.Chapter("Document").WithChildren([page]);
        var document = ProjectDocument.Rehydrate(
            Guid.NewGuid(), Path.GetFileNameWithoutExtension(path), DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow, DocumentSettings.Create(), [], [], null, [chapter]);
        return DocumentProject.Rehydrate(document);
    }

    private static string[] SplitLines(string text)
    {
        if (text.Length == 0) return [string.Empty];
        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
    }
}
