using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Collections.Immutable;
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
        return context.Build();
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
                context.Blocks.Add(BuiltInPluginContent.MathBlock(math.Lines.ToString().Trim()));
                return;

            case MdParagraphBlock paragraph when TryGetStandaloneImage(paragraph, out var image):
                await AddImageAsync(image, context, cancellationToken).ConfigureAwait(false);
                return;

            case MdParagraphBlock paragraph:
                context.Blocks.Add(new MerdParagraphBlock
                {
                    Role = quote ? ParagraphRole.Quote : ParagraphRole.Normal,
                    Runs = ConvertInlines(paragraph.Inline).ToImmutableArray()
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
                    items.Add(new ListItemContent { Runs = runs.Count == 0 ? [new InlineRun()] : runs.ToImmutableArray() });
                }
                context.Blocks.Add(new MERD.Domain.Blocks.ListBlock
                {
                    Ordered = list.IsOrdered,
                    StartIndex = int.TryParse(list.OrderedStart, out var start) ? Math.Max(1, start) : 1,
                    Items = items.ToImmutableArray()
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
                context.Blocks.Add(BuiltInPluginContent.Code(
                    code.Lines.ToString().TrimEnd(),
                    new ParagraphStyle()));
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
            context.AddAsset(asset);
            context.Blocks.Add(BuiltInPluginContent.Image(asset.Id, alt, alt));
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
                    result.Add(BuiltInPluginContent.InlineMath(math.Content.ToString().Trim(), style.Clone()));
                    break;
                case EmphasisInline emphasis:
                    var emphasized = style.Clone();
                    if (emphasis.DelimiterChar == '~') emphasized = emphasized.WithStrikethrough(true);
                    else if (emphasis.DelimiterCount >= 2) emphasized = emphasized.WithBold(true);
                    else emphasized = emphasized.WithItalic(true);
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
            HighlightHex = "#FFF0F0F0",
            Code = true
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
        private readonly List<MutableNode> _roots = [];
        private readonly Dictionary<Guid, ProjectAsset> _assets = [];

        public ImportContext(string title, string baseDirectory)
        {
            BaseDirectory = baseDirectory;
            Title = title;
            CurrentChapter = MutableNode.Chapter(title);
            CurrentPage = MutableNode.Page("Document");
            CurrentChapter.Children.Add(CurrentPage);
            _roots.Add(CurrentChapter);
        }

        public string BaseDirectory { get; }
        public string Title { get; }
        public MutableNode CurrentChapter { get; private set; }
        public MutableNode CurrentPage { get; private set; }
        public List<DocumentBlock> Blocks => CurrentPage.Blocks;
        public void AddAsset(ProjectAsset asset) => _assets.Add(asset.Id, asset);

        public MerdProject Build() => new()
        {
            Document = new MerdDocument { Title = Title, Nodes = _roots.Select(node => node.Freeze()).ToImmutableArray() },
            Assets = _assets.ToImmutableDictionary()
        };

        public void ApplyHeading(int level, string title)
        {
            title = string.IsNullOrWhiteSpace(title) ? "Untitled section" : title;
            if (level == 1)
            {
                RemoveCurrentPageIfEmpty();
                CurrentChapter = MutableNode.Chapter(title);
                CurrentPage = MutableNode.Page(title);
                CurrentChapter.Children.Add(CurrentPage);
                _roots.Add(CurrentChapter);
            }
            else if (level == 2)
            {
                RemoveCurrentPageIfEmpty();
                CurrentPage = MutableNode.Page(title);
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
            if (_roots.Count > 1)
            {
                _roots.RemoveAll(IsEmpty);
            }
            if (_roots.Count == 0)
            {
                var chapter = MutableNode.Chapter(Title);
                chapter.Children.Add(MutableNode.Page("Document"));
                _roots.Add(chapter);
            }
        }

        private static bool IsEmpty(MutableNode node)
            => node.IsPage ? node.Blocks.Count == 0 : node.Children.Count == 0 || node.Children.All(IsEmpty);

        private void RemoveCurrentPageIfEmpty()
        {
            if (CurrentPage.Blocks.Count != 0) return;
            CurrentChapter.Children.Remove(CurrentPage);
        }
    }

    private sealed class MutableNode
    {
        private MutableNode(DocumentNode source) { Source = source; }
        public DocumentNode Source { get; }
        public bool IsPage => Source.IsPage;
        public List<MutableNode> Children { get; } = [];
        public List<DocumentBlock> Blocks { get; } = [];
        public static MutableNode Chapter(string title) => new(DocumentNode.Chapter(title));
        public static MutableNode Page(string title) => new(DocumentNode.PageNode(title));
        public DocumentNode Freeze() => Source with
        {
            Children = Children.Select(child => child.Freeze()).ToImmutableArray(),
            Page = IsPage ? Source.Page! with
            {
                Blocks = (Blocks.Count == 0 ? [MerdParagraphBlock.FromText(string.Empty)] : Blocks).ToImmutableArray()
            } : null
        };
    }
}
