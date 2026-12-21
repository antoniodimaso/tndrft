using System.Text;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.ImportExport.Contracts;

namespace tndrft.ImportExport.Markdown;

public sealed class MarkdownExporter : IDocumentExporter, IDocumentExportArtifactProvider, IDocumentExportArtifactCleaner, IDocumentExportAnalyzer
{
    private readonly Dictionary<(string PluginId, string TypeId), MarkdownProjection> _projections;

    public MarkdownExporter(IEnumerable<MarkdownProjection>? projections = null)
        => _projections = (projections ?? [])
            .GroupBy(item => (item.PluginId, item.TypeId))
            .ToDictionary(group => group.Key, group => group.First());

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".md", ".markdown"];

    public IReadOnlyList<string> GetAuxiliaryDirectoryPaths(string documentPath)
        => [Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(documentPath))!,
            GetAssetDirectoryName(documentPath))];

    public void CleanupObsoleteArtifacts(string documentPath, IReadOnlyList<string> committedDirectoryPaths)
    {
        var fullPath = Path.GetFullPath(documentPath);
        var directory = Path.GetDirectoryName(fullPath)!;
        var prefix = Path.GetFileNameWithoutExtension(fullPath) + "_assets";
        var committed = committedDirectoryPaths
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in Directory.EnumerateDirectories(directory, prefix + "*", SearchOption.TopDirectoryOnly))
        {
            var fullCandidate = Path.GetFullPath(candidate);
            if (!committed.Contains(fullCandidate)
                && (string.Equals(Path.GetFileName(fullCandidate), prefix, StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(fullCandidate).StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)))
            {
                Directory.Delete(fullCandidate, recursive: true);
            }
        }
    }

    public IReadOnlyList<DocumentExportWarning> Analyze(DocumentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var warnings = new List<DocumentExportWarning>
        {
            new("page-layout", "Page layout and pagination are not preserved.")
        };
        var blocks = EnumerateBlocks(snapshot.Document).ToArray();
        if (blocks.Any(block => block is PluginBlock)
            || blocks.OfType<ParagraphBlock>().SelectMany(block => block.Runs).Any(run => run.PluginContent is not null)
            || blocks.OfType<ListBlock>().SelectMany(block => block.Items).SelectMany(item => item.Runs).Any(run => run.PluginContent is not null))
            warnings.Add(new("plugin-content", "Plug-in content is reduced to its fallback representation."));
        if (snapshot.Document.PluginStates.Length != 0)
            warnings.Add(new("plugin-state", "Plug-in document state is not included."));
        if (blocks.OfType<ParagraphBlock>().Any(HasUnsupportedFormatting)
            || blocks.OfType<ListBlock>().SelectMany(block => block.Items).SelectMany(item => item.Runs).Any(HasUnsupportedFormatting))
            warnings.Add(new("formatting", "Some text and paragraph formatting is simplified."));
        return warnings;
    }

    public async Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
    {
        var builder = new StringBuilder();
        var assetDirectoryName = GetAssetDirectoryName(path);
        var assetDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, assetDirectoryName);

        foreach (var root in project.Document.Nodes)
        {
            await WriteNodeAsync(root, 1, builder, project, assetDirectoryName, assetDirectory, _projections, cancellationToken).ConfigureAwait(false);
        }

        await File.WriteAllTextAsync(path, builder.ToString().TrimEnd() + Environment.NewLine, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteNodeAsync(
        DocumentNode node,
        int level,
        StringBuilder builder,
        DocumentProject project,
        string assetDirectoryName,
        string assetDirectory,
        IReadOnlyDictionary<(string PluginId, string TypeId), MarkdownProjection> projections,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (node.IsContainer)
        {
            var headingLevel = Math.Clamp(level, 1, 6);
            builder.Append(new string('#', headingLevel)).Append(' ').AppendLine(MarkdownEscaping.Text(node.Title)).AppendLine();
        }
        else if (node.Page is not null)
        {
            if (level > 1)
            {
                builder.Append("### ").AppendLine(MarkdownEscaping.Text(node.Title)).AppendLine();
            }
            await WritePageAsync(node.Page, builder, project, assetDirectoryName, assetDirectory, projections, cancellationToken).ConfigureAwait(false);
        }

        foreach (var child in node.Children)
        {
            await WriteNodeAsync(child, level + 1, builder, project, assetDirectoryName, assetDirectory, projections, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WritePageAsync(
        PageContent page,
        StringBuilder builder,
        DocumentProject project,
        string assetDirectoryName,
        string assetDirectory,
        IReadOnlyDictionary<(string PluginId, string TypeId), MarkdownProjection> projections,
        CancellationToken cancellationToken)
    {
        foreach (var block in page.Blocks)
        {
            switch (block)
            {
                case ParagraphBlock paragraph:
                    var prefix = paragraph.Role switch
                    {
                        tndrft.Domain.Styling.ParagraphRole.Title => "# ",
                        tndrft.Domain.Styling.ParagraphRole.Heading1 => "## ",
                        tndrft.Domain.Styling.ParagraphRole.Heading2 => "### ",
                        tndrft.Domain.Styling.ParagraphRole.Heading3 => "#### ",
                        tndrft.Domain.Styling.ParagraphRole.Quote => "> ",
                        _ => string.Empty
                    };
                    builder.Append(prefix).AppendLine(MarkdownInlineParser.ToMarkdown(paragraph.Runs, projections)).AppendLine();
                    break;
                case ListBlock list:
                    for (var index = 0; index < list.Items.Length; index++)
                    {
                        var marker = list.Ordered ? $"{list.StartIndex + index}. " : "- ";
                        builder.Append(marker).AppendLine(MarkdownInlineParser.ToMarkdown(list.Items[index].Runs, projections));
                    }
                    builder.AppendLine();
                    break;
                case HorizontalRuleBlock:
                    builder.AppendLine("---").AppendLine();
                    break;
                case PluginBlock plugin:
                    await WritePluginBlockAsync(
                        plugin,
                        builder,
                        project,
                        assetDirectoryName,
                        assetDirectory,
                        projections,
                        cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    private static async Task WritePluginBlockAsync(
        PluginBlock plugin,
        StringBuilder builder,
        DocumentProject project,
        string assetDirectoryName,
        string assetDirectory,
        IReadOnlyDictionary<(string PluginId, string TypeId), MarkdownProjection> projections,
        CancellationToken cancellationToken)
    {
        var exchange = ToExchange(plugin);
        projections.TryGetValue((plugin.PluginId, plugin.TypeId), out var projection);
        if (projection?.RenderBlock is { } render && render(exchange) is { } rendered)
        {
            builder.AppendLine(rendered.TrimEnd()).AppendLine();
            return;
        }

        var recovery = plugin.RecoveryRepresentation;
        if (recovery?.PreviewAssetId is Guid previewId && project.FindAsset(previewId) is { } preview)
        {
            Directory.CreateDirectory(assetDirectory);
            var extension = Path.GetExtension(preview.FileName).ToLowerInvariant();
            var outputName = $"{preview.Id:N}{extension}";
            await WriteAssetAsync(preview, Path.Combine(assetDirectory, outputName), cancellationToken).ConfigureAwait(false);
            var relative = Path.Combine(assetDirectoryName, outputName).Replace('\\', '/');
            builder.Append("![")
                .Append(MarkdownEscaping.Text(recovery.Label))
                .Append("](")
                .Append(relative)
                .AppendLine(")")
                .AppendLine();
            return;
        }

        var text = recovery?.PlainText;
        if (!string.IsNullOrWhiteSpace(text))
        {
            builder.AppendLine(MarkdownEscaping.Text(text)).AppendLine();
            return;
        }

        builder.Append("> [Plug-in content: ")
            .Append(MarkdownEscaping.Text(plugin.PluginId))
            .Append(':')
            .Append(MarkdownEscaping.Text(plugin.TypeId))
            .AppendLine("]")
            .AppendLine();
    }

    private static ExchangePluginContent ToExchange(PluginBlock plugin)
        => new(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds,
            plugin.RecoveryRepresentation is null ? null : new ExchangePluginRecoveryRepresentation(
                plugin.RecoveryRepresentation.Label, plugin.RecoveryRepresentation.PlainText, plugin.RecoveryRepresentation.PreviewAssetId),
            plugin.ExtensionData);

    private static async Task WriteAssetAsync(
        ProjectAsset asset,
        string path,
        CancellationToken cancellationToken)
    {
        await using var source = await asset.Content.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        await using var destination = new FileStream(
            path, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await source.CopyToAsync(destination, 64 * 1024, cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<DocumentBlock> EnumerateBlocks(ProjectDocument document)
    {
        var pending = new Stack<DocumentBlock>(document.Traverse()
            .Where(node => node.Page is not null)
            .SelectMany(node => node.Page!.Blocks)
            .Reverse());
        while (pending.TryPop(out var block))
        {
            yield return block;
        }
    }

    private static bool HasUnsupportedFormatting(ParagraphBlock paragraph)
        => paragraph.Style.Alignment != tndrft.Domain.Styling.ParagraphAlignment.Left
            || paragraph.Style.FirstLineIndentMm != 0
            || paragraph.Style.LeftIndentMm != 0
            || paragraph.Style.RightIndentMm != 0
            || paragraph.Runs.Any(HasUnsupportedFormatting);

    private static bool HasUnsupportedFormatting(InlineRun run)
        => run.Style.Underline
            || run.Style.Superscript
            || run.Style.Subscript
            || run.Style.HighlightHex is not null
            || !string.Equals(run.Style.ForegroundHex, "#FF000000", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(run.Style.FontFamily, tndrft.Domain.Styling.TextStyle.DefaultFontFamily, StringComparison.Ordinal)
            || run.Style.FontSizePt != tndrft.Domain.Styling.TextStyle.DefaultFontSizePt;

    private static string GetAssetDirectoryName(string documentPath)
    {
        var baseName = Path.GetFileNameWithoutExtension(documentPath) + "_assets";
        var parentName = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(documentPath))) ?? string.Empty;
        if (parentName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            var withoutSuffix = parentName[..^4];
            var separator = withoutSuffix.LastIndexOf('.');
            var token = separator >= 0 ? withoutSuffix[(separator + 1)..] : string.Empty;
            if (Guid.TryParseExact(token, "N", out _))
            {
                return baseName + "." + token.ToLowerInvariant();
            }
        }
        return baseName;
    }

}
