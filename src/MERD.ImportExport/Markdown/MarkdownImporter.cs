using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Validation;
using MdBlock = Markdig.Syntax.Block;
using MdCodeBlock = Markdig.Syntax.CodeBlock;
using MdListBlock = Markdig.Syntax.ListBlock;
using MdMathBlock = Markdig.Extensions.Mathematics.MathBlock;
using MdParagraphBlock = Markdig.Syntax.ParagraphBlock;
using MerdParagraphBlock = MERD.Domain.Blocks.ParagraphBlock;

namespace MERD.ImportExport.Markdown;

public sealed class MarkdownImporter : IDocumentImporter
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseMathematics()
        .Build();

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".md", ".markdown"];

    public async Task<MerdProject> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        ImportSafety.ValidateSourceFile(path, ImportSafety.MaxTextDocumentBytes);
        var markdown = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var context = new ImportContext(
            ImportSafety.DocumentTitleFromPath(path),
            Path.GetDirectoryName(Path.GetFullPath(path)) ?? Environment.CurrentDirectory);
        var parsed = Markdig.Markdown.Parse(markdown, Pipeline);

        foreach (var block in parsed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (block is HeadingBlock heading)
            {
                context.ApplyHeading(heading.Level, InlineText(heading.Inline).Trim());
                continue;
            }
            await AddBlockAsync(block, context, cancellationToken).ConfigureAwait(false);
        }

        context.RemoveEmptyPlaceholderRoots();
        foreach (var page in context.Project.Document.Traverse().Where(node => node.IsPage).Select(node => node.Page!))
        {
            if (page.Blocks.Count == 0) page.Blocks.Add(MerdParagraphBlock.FromText(string.Empty));
        }
        return context.Project;
    }

    private static async Task AddBlockAsync(
        MdBlock block,
        ImportContext context,
        CancellationToken cancellationToken,
        bool quote = false)
    {
        switch (block)
        {
            case MdMathBlock math:
                context.Blocks.Add(new MERD.Domain.Blocks.MathBlock { Latex = math.Lines.ToString().Trim() });
                return;

            case MdParagraphBlock paragraph when TryGetStandaloneImage(paragraph, out var image):
                await AddImageAsync(image, context, cancellationToken).ConfigureAwait(false);
                return;

            case MdParagraphBlock paragraph:
                context.Blocks.Add(new MerdParagraphBlock
                {
                    Role = quote ? ParagraphRole.Quote : ParagraphRole.Normal,
                    Runs = ConvertInlines(paragraph.Inline)
                });
                return;

            case MdListBlock list:
                var items = new List<ListItemContent>();
                foreach (var item in list.OfType<ListItemBlock>())
                {
                    var runs = new List<InlineRun>();
                    foreach (var paragraph in DescendantParagraphs(item))
                    {
                        if (runs.Count != 0) runs.Add(new InlineRun { Text = Environment.NewLine });
                        runs.AddRange(ConvertInlines(paragraph.Inline));
                    }
                    items.Add(new ListItemContent { Runs = runs.Count == 0 ? [new InlineRun()] : runs });
                }
                context.Blocks.Add(new MERD.Domain.Blocks.ListBlock
                {
                    Ordered = list.IsOrdered,
                    StartIndex = int.TryParse(list.OrderedStart, out var start) ? Math.Max(1, start) : 1,
                    Items = items
                });
                return;

            case QuoteBlock quoteBlock:
                foreach (var child in quoteBlock)
                {
                    await AddBlockAsync(child, context, cancellationToken, quote: true).ConfigureAwait(false);
                }
                return;

            case ThematicBreakBlock:
                context.Blocks.Add(new HorizontalRuleBlock());
                return;

            case MdCodeBlock code:
                context.Blocks.Add(new MerdParagraphBlock
                {
                    Role = ParagraphRole.Code,
                    Runs =
                    [
                        new InlineRun
                        {
                            Text = code.Lines.ToString().TrimEnd(),
                            Style = CodeStyle()
                        }
                    ]
                });
                return;

            case ContainerBlock container:
                foreach (var child in container)
                {
                    await AddBlockAsync(child, context, cancellationToken, quote).ConfigureAwait(false);
                }
                return;

            case LeafBlock leaf when leaf.Lines.Count != 0:
                context.Blocks.Add(new MerdParagraphBlock
                {
                    Role = quote ? ParagraphRole.Quote : ParagraphRole.Normal,
                    Runs = [new InlineRun { Text = leaf.Lines.ToString() }]
                });
                return;
        }
    }

    private static async Task AddImageAsync(
        LinkInline image,
        ImportContext context,
        CancellationToken cancellationToken)
    {
        var source = Uri.UnescapeDataString(image.Url ?? string.Empty).Trim();
        var alt = InlineText(image).Trim();
        if (ImportSafety.TryResolveContainedFile(context.BaseDirectory, source, out var imagePath))
        {
            ImportSafety.ValidateSourceFile(imagePath, DomainRules.MaxAssetBytes);
            var data = await File.ReadAllBytesAsync(imagePath, cancellationToken).ConfigureAwait(false);
            var asset = ProjectAsset.FromOwnedBytes(
                Guid.NewGuid(),
                Path.GetFileName(imagePath),
                GetMediaType(imagePath),
                data);
            context.Project.Assets.Add(asset.Id, asset);
            context.Blocks.Add(new ImageBlock
            {
                AssetId = asset.Id,
                AltText = alt,
                Caption = alt
            });
            return;
        }

        context.Blocks.Add(MerdParagraphBlock.FromText(
            Uri.TryCreate(source, UriKind.Absolute, out _)
                ? $"[External image omitted: {source}]"
                : $"[Image not found: {source}]"));
    }

    private static List<InlineRun> ConvertInlines(ContainerInline? container)
    {
        var result = new List<InlineRun>();
        AppendInlines(container?.FirstChild, new TextStyle(), result);
        return result.Count == 0 ? [new InlineRun()] : result;
    }

    private static void AppendInlines(Inline? current, TextStyle style, List<InlineRun> result)
    {
        while (current is not null)
        {
            switch (current)
            {
                case LiteralInline literal:
                    AddText(result, literal.Content.ToString(), style);
                    break;
                case LineBreakInline:
                    AddText(result, Environment.NewLine, style);
                    break;
                case CodeInline code:
                    AddText(result, code.Content, CodeStyle());
                    break;
                case MathInline math:
                    result.Add(new InlineRun { MathLatex = math.Content.ToString().Trim() });
                    break;
                case EmphasisInline emphasis:
                    var emphasized = style.Clone();
                    if (emphasis.DelimiterChar == '~') emphasized.Strikethrough = true;
                    else if (emphasis.DelimiterCount >= 2) emphasized.Bold = true;
                    else emphasized.Italic = true;
                    AppendInlines(emphasis.FirstChild, emphasized, result);
                    break;
                case LinkInline link when link.IsImage:
                    AddText(result, $"[{InlineText(link)}] ({link.Url})", style);
                    break;
                case LinkInline link:
                    var before = result.Count;
                    AppendInlines(link.FirstChild, style, result);
                    if (result.Count == before) AddText(result, link.Url ?? string.Empty, style);
                    else if (!string.IsNullOrWhiteSpace(link.Url)) AddText(result, $" ({link.Url})", style);
                    break;
                case AutolinkInline autoLink:
                    AddText(result, autoLink.Url, style);
                    break;
                case HtmlEntityInline entity:
                    AddText(result, entity.Transcoded.ToString(), style);
                    break;
                case HtmlInline html:
                    AddText(result, html.Tag, style);
                    break;
                case ContainerInline nested:
                    AppendInlines(nested.FirstChild, style, result);
                    break;
            }
            current = current.NextSibling;
        }
    }

    private static void AddText(List<InlineRun> result, string? text, TextStyle style)
    {
        if (string.IsNullOrEmpty(text)) return;
        result.Add(new InlineRun { Text = text, Style = style.Clone() });
    }

    private static TextStyle CodeStyle()
        => new()
        {
            FontFamily = "Cascadia Mono",
            FontSizePt = TextStyle.DefaultFontSizePt,
            ForegroundHex = "#FF202020",
            HighlightHex = "#FFF0F0F0"
        };

    private static bool TryGetStandaloneImage(MdParagraphBlock paragraph, out LinkInline image)
    {
        image = null!;
        var current = paragraph.Inline?.FirstChild;
        while (current is LiteralInline literal && string.IsNullOrWhiteSpace(literal.Content.ToString()))
        {
            current = current.NextSibling;
        }
        if (current is not LinkInline { IsImage: true } candidate) return false;
        var remaining = current.NextSibling;
        while (remaining is LiteralInline literal && string.IsNullOrWhiteSpace(literal.Content.ToString()))
        {
            remaining = remaining.NextSibling;
        }
        if (remaining is not null) return false;
        image = candidate;
        return true;
    }

    private static IEnumerable<MdParagraphBlock> DescendantParagraphs(ContainerBlock root)
    {
        foreach (var child in root)
        {
            if (child is MdParagraphBlock paragraph) yield return paragraph;
            if (child is ContainerBlock nested && child is not MdListBlock)
            {
                foreach (var descendant in DescendantParagraphs(nested)) yield return descendant;
            }
        }
    }

    private static string InlineText(ContainerInline? container)
    {
        var builder = new System.Text.StringBuilder();
        AppendPlain(container?.FirstChild, builder);
        return builder.ToString();
    }

    private static void AppendPlain(Inline? current, System.Text.StringBuilder builder)
    {
        while (current is not null)
        {
            switch (current)
            {
                case LiteralInline literal: builder.Append(literal.Content); break;
                case CodeInline code: builder.Append(code.Content); break;
                case AutolinkInline autoLink: builder.Append(autoLink.Url); break;
                case HtmlEntityInline entity: builder.Append(entity.Transcoded); break;
                case LineBreakInline: builder.AppendLine(); break;
                case ContainerInline nested: AppendPlain(nested.FirstChild, builder); break;
            }
            current = current.NextSibling;
        }
    }

    private static string GetMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        _ => "application/octet-stream"
    };

    private sealed class ImportContext
    {
        public ImportContext(string title, string baseDirectory)
        {
            BaseDirectory = baseDirectory;
            Project = new MerdProject
            {
                Document = new MerdDocument { Title = title, Nodes = [] }
            };
            CurrentChapter = DocumentNode.Chapter(title);
            CurrentPage = DocumentNode.PageNode("Document");
            CurrentPage.Page!.Blocks.Clear();
            CurrentChapter.Children.Add(CurrentPage);
            Project.Document.Nodes.Add(CurrentChapter);
        }

        public string BaseDirectory { get; }
        public MerdProject Project { get; }
        public DocumentNode CurrentChapter { get; private set; }
        public DocumentNode CurrentPage { get; private set; }
        public List<DocumentBlock> Blocks => CurrentPage.Page!.Blocks;

        public void ApplyHeading(int level, string title)
        {
            title = string.IsNullOrWhiteSpace(title) ? "Untitled section" : title;
            if (level == 1)
            {
                RemoveCurrentPageIfEmpty();
                CurrentChapter = DocumentNode.Chapter(title);
                CurrentPage = DocumentNode.PageNode(title);
                CurrentPage.Page!.Blocks.Clear();
                CurrentChapter.Children.Add(CurrentPage);
                Project.Document.Nodes.Add(CurrentChapter);
            }
            else if (level == 2)
            {
                RemoveCurrentPageIfEmpty();
                CurrentPage = DocumentNode.PageNode(title);
                CurrentPage.Page!.Blocks.Clear();
                CurrentChapter.Children.Add(CurrentPage);
            }
            else
            {
                Blocks.Add(new MerdParagraphBlock
                {
                    Role = level switch
                    {
                        3 => ParagraphRole.Heading1,
                        4 => ParagraphRole.Heading2,
                        _ => ParagraphRole.Heading3
                    },
                    Runs = [new InlineRun { Text = title }]
                });
            }
        }

        public void RemoveEmptyPlaceholderRoots()
        {
            if (Project.Document.Nodes.Count > 1)
            {
                Project.Document.Nodes.RemoveAll(IsEmpty);
            }
            if (Project.Document.Nodes.Count == 0)
            {
                var chapter = DocumentNode.Chapter(Project.Document.Title);
                chapter.Children.Add(DocumentNode.PageNode("Document"));
                Project.Document.Nodes.Add(chapter);
            }
        }

        private static bool IsEmpty(DocumentNode node)
            => node.IsPage
                ? node.Page is null || node.Page.Blocks.Count == 0
                : node.Children.Count == 0 || node.Children.All(IsEmpty);

        private void RemoveCurrentPageIfEmpty()
        {
            if (CurrentPage.Page?.Blocks.Count != 0) return;
            CurrentChapter.Children.Remove(CurrentPage);
        }
    }
}
