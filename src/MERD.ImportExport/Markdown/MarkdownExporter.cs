using System.Text;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.ImportExport.Markdown;

public sealed class MarkdownExporter : IDocumentExporter, IDocumentExportArtifactProvider, IDocumentExportArtifactCleaner, IDocumentExportAnalyzer
{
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

    public IReadOnlyList<DocumentExportWarning> Analyze(MerdProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var warnings = new List<DocumentExportWarning>
        {
            new("page-layout", "Page layout and pagination are not preserved.")
        };
        var blocks = EnumerateBlocks(project).ToArray();
        if (blocks.Any(block => block is DrawingBlock
            || block is PluginBlock plugin && BuiltInPluginContent.Is(plugin, BuiltInPluginContent.MediaPluginId, "canvas")))
            warnings.Add(new("drawings", "Drawings are replaced by a text notice."));
        if (blocks.Any(block => block is PluginBlock)
            || blocks.OfType<ParagraphBlock>().SelectMany(block => block.Runs).Any(run => run.PluginContent is not null)
            || blocks.OfType<ListBlock>().SelectMany(block => block.Items).SelectMany(item => item.Runs).Any(run => run.PluginContent is not null))
            warnings.Add(new("plugin-content", "Plug-in content is reduced to its fallback representation."));
        if (project.Document.PluginStates.Count != 0)
            warnings.Add(new("plugin-state", "Plug-in document state is not included."));
        if (blocks.OfType<ParagraphBlock>().Any(HasUnsupportedFormatting)
            || blocks.OfType<ListBlock>().SelectMany(block => block.Items).SelectMany(item => item.Runs).Any(HasUnsupportedFormatting))
            warnings.Add(new("formatting", "Some text and paragraph formatting is simplified."));
        return warnings;
    }

    public async Task ExportAsync(MerdProject project, string path, CancellationToken cancellationToken = default)
    {
        var builder = new StringBuilder();
        var assetDirectoryName = GetAssetDirectoryName(path);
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
            builder.Append(new string('#', headingLevel)).Append(' ').AppendLine(MarkdownEscaping.Text(node.Title)).AppendLine();
        }
        else if (node.Page is not null)
        {
            if (level > 1)
            {
                builder.Append("### ").AppendLine(MarkdownEscaping.Text(node.Title)).AppendLine();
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
                    builder.Append("![").Append(MarkdownEscaping.Text(image.AltText)).Append("](").Append(relative).AppendLine(")").AppendLine();
                    break;
                case DrawingBlock:
                    builder.AppendLine("> [MERD drawing cannot be represented in plain Markdown.]\n");
                    break;
                case HorizontalRuleBlock:
                    builder.AppendLine("---").AppendLine();
                    break;
                case DefinitionBlock definition:
                    builder.Append("> **").Append(MarkdownEscaping.Text(definition.Term)).AppendLine("**");
                    foreach (var line in definition.PlainText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                    {
                        builder.Append("> ").AppendLine(MarkdownEscaping.Text(line));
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
        if (BuiltInPluginContent.Is(plugin, BuiltInPluginContent.MathPluginId, "formula"))
        {
            builder.AppendLine("$$").AppendLine(BuiltInPluginContent.Text(plugin, "latex")).AppendLine("$$").AppendLine();
            return;
        }
        if (BuiltInPluginContent.Is(plugin, BuiltInPluginContent.CodePluginId, "code"))
        {
            builder.AppendLine("```").AppendLine(BuiltInPluginContent.Text(plugin)).AppendLine("```").AppendLine();
            return;
        }
        if (BuiltInPluginContent.Is(plugin, BuiltInPluginContent.MediaPluginId, "image")
            && project.FindAsset(BuiltInPluginContent.AssetId(plugin)) is { } image)
        {
            Directory.CreateDirectory(assetDirectory);
            var outputName = $"{image.Id:N}{Path.GetExtension(image.FileName).ToLowerInvariant()}";
            await File.WriteAllBytesAsync(Path.Combine(assetDirectory, outputName), image.Data, cancellationToken).ConfigureAwait(false);
            var relative = Path.Combine(assetDirectoryName, outputName).Replace('\\', '/');
            var alt = plugin.Data["alt"]?.GetValue<string>() ?? plugin.Fallback?.PlainText ?? string.Empty;
            builder.Append("![").Append(MarkdownEscaping.Text(alt)).Append("](").Append(relative).AppendLine(")").AppendLine();
            return;
        }
        if (BuiltInPluginContent.Is(plugin, BuiltInPluginContent.DictionaryPluginId, "definition"))
        {
            var term = plugin.Data["term"]?.GetValue<string>() ?? plugin.Fallback?.Label ?? "Definition";
            builder.Append("> **").Append(MarkdownEscaping.Text(term)).AppendLine("**");
            foreach (var line in (plugin.Fallback?.PlainText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                builder.Append("> ").AppendLine(MarkdownEscaping.Text(line));
            builder.AppendLine();
            return;
        }
        if (BuiltInPluginContent.Is(plugin, BuiltInPluginContent.MediaPluginId, "canvas"))
        {
            builder.AppendLine("> [MERD drawing cannot be represented in plain Markdown.]\n");
            return;
        }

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
                .Append(MarkdownEscaping.Text(fallback.Label))
                .Append("](")
                .Append(relative)
                .AppendLine(")")
                .AppendLine();
            return;
        }

        var text = fallback?.PlainText;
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

    private static IEnumerable<DocumentBlock> EnumerateBlocks(MerdProject project)
    {
        var pending = new Stack<DocumentBlock>(project.Document.Traverse()
            .Where(node => node.Page is not null)
            .SelectMany(node => node.Page!.Blocks)
            .Reverse());
        while (pending.TryPop(out var block))
        {
            yield return block;
            if (block is DefinitionBlock definition)
            {
                for (var index = definition.Blocks.Count - 1; index >= 0; index--)
                    pending.Push(definition.Blocks[index]);
            }
        }
    }

    private static bool HasUnsupportedFormatting(ParagraphBlock paragraph)
        => paragraph.Style.Alignment != MERD.Domain.Styling.ParagraphAlignment.Left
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
            || !string.Equals(run.Style.FontFamily, MERD.Domain.Styling.TextStyle.DefaultFontFamily, StringComparison.Ordinal)
            || run.Style.FontSizePt != MERD.Domain.Styling.TextStyle.DefaultFontSizePt;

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
