using System.Text;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.ImportExport.Markdown;

public sealed class MarkdownExporter : IDocumentExporter, IDocumentExportArtifactProvider
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".md", ".markdown"];

    public IReadOnlyList<string> GetAuxiliaryDirectoryPaths(string documentPath)
        => [Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(documentPath))!,
            Path.GetFileNameWithoutExtension(documentPath) + "_assets")];

    public async Task ExportAsync(MerdProject project, string path, CancellationToken cancellationToken = default)
    {
        var builder = new StringBuilder();
        var assetDirectoryName = Path.GetFileNameWithoutExtension(path) + "_assets";
        var assetDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, assetDirectoryName);

        foreach (var root in project.Document.Nodes)
        {
            await WriteNodeAsync(root, 1, builder, project, assetDirectoryName, assetDirectory, cancellationToken).ConfigureAwait(false);
        }

        await File.WriteAllTextAsync(path, builder.ToString().TrimEnd() + Environment.NewLine, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteNodeAsync(
        DocumentNode node,
        int level,
        StringBuilder builder,
        MerdProject project,
        string assetDirectoryName,
        string assetDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (node.IsContainer)
        {
            var headingLevel = Math.Clamp(level, 1, 6);
            builder.Append(new string('#', headingLevel)).Append(' ').AppendLine(node.Title).AppendLine();
        }
        else if (node.Page is not null)
        {
            if (level > 1)
            {
                builder.Append("### ").AppendLine(node.Title).AppendLine();
            }
            await WritePageAsync(node.Page, builder, project, assetDirectoryName, assetDirectory, cancellationToken).ConfigureAwait(false);
        }

        foreach (var child in node.Children)
        {
            await WriteNodeAsync(child, level + 1, builder, project, assetDirectoryName, assetDirectory, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WritePageAsync(
        PageContent page,
        StringBuilder builder,
        MerdProject project,
        string assetDirectoryName,
        string assetDirectory,
        CancellationToken cancellationToken)
    {
        foreach (var block in page.Blocks)
        {
            switch (block)
            {
                case ParagraphBlock paragraph:
                    var prefix = paragraph.Role switch
                    {
                        MERD.Domain.Styling.ParagraphRole.Title => "# ",
                        MERD.Domain.Styling.ParagraphRole.Heading1 => "## ",
                        MERD.Domain.Styling.ParagraphRole.Heading2 => "### ",
                        MERD.Domain.Styling.ParagraphRole.Heading3 => "#### ",
                        MERD.Domain.Styling.ParagraphRole.Quote => "> ",
                        _ => string.Empty
                    };
                    builder.Append(prefix).AppendLine(MarkdownInlineParser.ToMarkdown(paragraph.Runs)).AppendLine();
                    break;
                case ListBlock list:
                    for (var index = 0; index < list.Items.Count; index++)
                    {
                        var marker = list.Ordered ? $"{list.StartIndex + index}. " : "- ";
                        builder.Append(marker).AppendLine(MarkdownInlineParser.ToMarkdown(list.Items[index].Runs));
                    }
                    builder.AppendLine();
                    break;
                case MathBlock math:
                    builder.AppendLine("$$").AppendLine(math.Latex).AppendLine("$$").AppendLine();
                    break;
                case ImageBlock image when project.FindAsset(image.AssetId) is { } asset:
                    Directory.CreateDirectory(assetDirectory);
                    var outputName = $"{asset.Id:N}{Path.GetExtension(asset.FileName).ToLowerInvariant()}";
                    await File.WriteAllBytesAsync(Path.Combine(assetDirectory, outputName), asset.Data, cancellationToken).ConfigureAwait(false);
                    var relative = Path.Combine(assetDirectoryName, outputName).Replace('\\', '/');
                    builder.Append("![").Append(image.AltText).Append("](").Append(relative).AppendLine(")").AppendLine();
                    break;
                case DrawingBlock:
                    builder.AppendLine("> [MERD drawing cannot be represented in plain Markdown.]\n");
                    break;
                case HorizontalRuleBlock:
                    builder.AppendLine("---").AppendLine();
                    break;
                case DefinitionBlock definition:
                    builder.Append("> **").Append(definition.Term.Replace("*", "\\*", StringComparison.Ordinal)).AppendLine("**");
                    foreach (var line in definition.PlainText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                    {
                        builder.Append("> ").AppendLine(line);
                    }
                    builder.AppendLine();
                    break;
                case PluginBlock plugin:
                    await WritePluginBlockAsync(
                        plugin,
                        builder,
                        project,
                        assetDirectoryName,
                        assetDirectory,
                        cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    private static async Task WritePluginBlockAsync(
        PluginBlock plugin,
        StringBuilder builder,
        MerdProject project,
        string assetDirectoryName,
        string assetDirectory,
        CancellationToken cancellationToken)
    {
        var fallback = plugin.Fallback;
        if (fallback?.PreviewAssetId is Guid previewId && project.FindAsset(previewId) is { } preview)
        {
            Directory.CreateDirectory(assetDirectory);
            var extension = Path.GetExtension(preview.FileName).ToLowerInvariant();
            var outputName = $"{preview.Id:N}{extension}";
            await File.WriteAllBytesAsync(
                Path.Combine(assetDirectory, outputName),
                preview.Data,
                cancellationToken).ConfigureAwait(false);
            var relative = Path.Combine(assetDirectoryName, outputName).Replace('\\', '/');
            builder.Append("![")
                .Append(fallback.Label)
                .Append("](")
                .Append(relative)
                .AppendLine(")")
                .AppendLine();
            return;
        }

        var text = fallback?.PlainText;
        if (!string.IsNullOrWhiteSpace(text))
        {
            builder.AppendLine(text).AppendLine();
            return;
        }

        builder.Append("> [Plug-in content: ")
            .Append(plugin.PluginId)
            .Append(':')
            .Append(plugin.TypeId)
            .AppendLine("]")
            .AppendLine();
    }

}
