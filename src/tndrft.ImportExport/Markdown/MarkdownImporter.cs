using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Collections.Immutable;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Domain.Validation;
using tndrft.ImportExport.Contracts;
using MdBlock = Markdig.Syntax.Block;
using MdCodeBlock = Markdig.Syntax.CodeBlock;
using MdListBlock = Markdig.Syntax.ListBlock;
using MdMathBlock = Markdig.Extensions.Mathematics.MathBlock;
using MdParagraphBlock = Markdig.Syntax.ParagraphBlock;
using DomainParagraphBlock = tndrft.Domain.Blocks.ParagraphBlock;

namespace tndrft.ImportExport.Markdown;

public sealed class MarkdownImporter : IDocumentImporter
{
    private readonly IReadOnlyList<MarkdownProjection> _projections;

    public MarkdownImporter(IEnumerable<MarkdownProjection>? projections = null)
        => _projections = (projections ?? []).ToArray();

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseMathematics()
        .Build();

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".md", ".markdown"];

    public async Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default)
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
            await AddBlockAsync(block, context, _projections, cancellationToken).ConfigureAwait(false);
        }

        context.RemoveEmptyPlaceholderRoots();
        return context.Build();
    }

    private static async Task AddBlockAsync(
        MdBlock block,
        ImportContext context,
        IReadOnlyList<MarkdownProjection> projections,
        CancellationToken cancellationToken,
        bool quote = false)
    {
        switch (block)
        {
            case MdMathBlock math:
                if (TryParseBlock(projections, math.Lines.ToString().Trim()) is { } mathContent)
                    context.Blocks.Add(PluginBlock.Create(
                        Guid.NewGuid(), mathContent.PluginId, mathContent.TypeId, mathContent.SchemaVersion,
                        mathContent.Payload, mathContent.AssetIds, ToRecovery(mathContent.Fallback), mathContent.ExtensionData));
                else
                    context.Blocks.Add(DomainParagraphBlock.FromText(math.Lines.ToString().Trim()));
                return;

            case MdParagraphBlock paragraph when TryGetStandaloneImage(paragraph, out var image):
                await AddImageAsync(image, context, cancellationToken).ConfigureAwait(false);
                return;

            case MdParagraphBlock paragraph:
                context.Blocks.Add(DomainParagraphBlock.Create(
                    quote ? ParagraphRole.Quote : ParagraphRole.Normal,
                    ParagraphStyle.Default,
                    ConvertInlines(paragraph.Inline, projections)));
                return;

            case MdListBlock list:
                var items = new List<ListItemContent>();
                foreach (var item in list.OfType<ListItemBlock>())
                {
                    var runs = new List<InlineRun>();
                    foreach (var paragraph in DescendantParagraphs(item))
                    {
                        if (runs.Count != 0) runs.Add(InlineRun.FromText(Environment.NewLine));
                        runs.AddRange(ConvertInlines(paragraph.Inline, projections));
                    }
                    items.Add(ListItemContent.Create(
                        ParagraphStyle.Default,
                        runs.Count == 0 ? [InlineRun.FromText(string.Empty)] : runs));
                }
                context.Blocks.Add(tndrft.Domain.Blocks.ListBlock.Create(
                    list.IsOrdered,
                    int.TryParse(list.OrderedStart, out var start) ? Math.Max(1, start) : 1,
                    items));
                return;

            case QuoteBlock quoteBlock:
                foreach (var child in quoteBlock)
                {
                    await AddBlockAsync(child, context, projections, cancellationToken, quote: true).ConfigureAwait(false);
                }
                return;

            case ThematicBreakBlock:
                context.Blocks.Add(HorizontalRuleBlock.Create());
                return;

            case MdCodeBlock code:
                if (TryParseBlock(projections, code.Lines.ToString().TrimEnd()) is { } codeContent)
                    context.Blocks.Add(PluginBlock.Create(
                        Guid.NewGuid(), codeContent.PluginId, codeContent.TypeId, codeContent.SchemaVersion,
                        codeContent.Payload, codeContent.AssetIds, ToRecovery(codeContent.Fallback), codeContent.ExtensionData));
                else
                    context.Blocks.Add(DomainParagraphBlock.FromText(code.Lines.ToString().TrimEnd(), ParagraphRole.Code));
                return;

            case ContainerBlock container:
                foreach (var child in container)
                {
                    await AddBlockAsync(child, context, projections, cancellationToken, quote).ConfigureAwait(false);
                }
                return;

            case LeafBlock leaf when leaf.Lines.Count != 0:
                context.Blocks.Add(DomainParagraphBlock.Create(
                    quote ? ParagraphRole.Quote : ParagraphRole.Normal,
                    ParagraphStyle.Default,
                    [InlineRun.FromText(leaf.Lines.ToString())]));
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
            var asset = ProjectAsset.Create(
                Guid.NewGuid(),
                Path.GetFileName(imagePath),
                GetMediaType(imagePath),
                data);
            context.AddAsset(asset);
            context.Blocks.Add(DomainParagraphBlock.FromText(
                $"[Image: {alt}] ({Path.Combine(Path.GetFileName(context.BaseDirectory), Path.GetFileName(imagePath))})"));
            return;
        }

        context.Blocks.Add(DomainParagraphBlock.FromText(
            Uri.TryCreate(source, UriKind.Absolute, out _)
                ? $"[External image omitted: {source}]"
                : $"[Image not found: {source}]"));
    }

    private static List<InlineRun> ConvertInlines(
        ContainerInline? container,
        IReadOnlyList<MarkdownProjection> projections)
    {
        var result = new List<InlineRun>();
        AppendInlines(container?.FirstChild, TextStyle.Default, result, projections);
        return result.Count == 0 ? [InlineRun.FromText(string.Empty)] : result;
    }

    private static void AppendInlines(
        Inline? current,
        TextStyle style,
        List<InlineRun> result,
        IReadOnlyList<MarkdownProjection> projections)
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
                    if (TryParseInline(projections, math.Content.ToString().Trim()) is { } mathContent)
                    {
                        result.Add(InlineRun.Create(
                            Guid.NewGuid(), string.Empty, style.Clone(),
                            PluginInlineContent.Create(
                                mathContent.PluginId, mathContent.TypeId, mathContent.SchemaVersion,
                                mathContent.Payload, mathContent.AssetIds, ToRecovery(mathContent.Fallback),
                                mathContent.ExtensionData)));
                    }
                    else AddText(result, math.Content.ToString(), style);
                    break;
                case EmphasisInline emphasis:
                    var emphasized = style.Clone();
                    if (emphasis.DelimiterChar == '~') emphasized = emphasized.WithStrikethrough(true);
                    else if (emphasis.DelimiterCount >= 2) emphasized = emphasized.WithBold(true);
                    else emphasized = emphasized.WithItalic(true);
                    AppendInlines(emphasis.FirstChild, emphasized, result, projections);
                    break;
                case LinkInline link when link.IsImage:
                    AddText(result, $"[{InlineText(link)}] ({link.Url})", style);
                    break;
                case LinkInline link:
                    var before = result.Count;
                    AppendInlines(link.FirstChild, style, result, projections);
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
                    AppendInlines(nested.FirstChild, style, result, projections);
                    break;
            }
            current = current.NextSibling;
        }
    }

    private static void AddText(List<InlineRun> result, string? text, TextStyle style)
    {
        if (string.IsNullOrEmpty(text)) return;
        result.Add(InlineRun.FromText(text, style.Clone()));
    }

    private static TextStyle CodeStyle()
        => TextStyle.Create(
            "Cascadia Mono",
            TextStyle.DefaultFontSizePt,
            "#FF202020",
            "#FFF0F0F0",
            code: true);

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

        public DocumentProject Build()
        {
            var created = DocumentProject.CreateNew(Title);
            return created
                .WithDocument(created.Document.WithNodes(_roots.Select(node => node.Freeze())))
                .WithAssets(_assets.ToImmutableDictionary());
        }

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
                Blocks.Add(DomainParagraphBlock.Create(
                    level switch
                    {
                        3 => ParagraphRole.Heading1,
                        4 => ParagraphRole.Heading2,
                        _ => ParagraphRole.Heading3
                    },
                    ParagraphStyle.Default,
                    [InlineRun.FromText(title)]));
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

    private static ExchangePluginContent? TryParseBlock(
        IReadOnlyList<MarkdownProjection> projections, string text)
        => projections.Select(projection => projection.ParseBlock?.Invoke(text))
            .FirstOrDefault(content => content is not null);

    private static ExchangePluginContent? TryParseInline(
        IReadOnlyList<MarkdownProjection> projections, string text)
        => projections.Select(projection => projection.ParseInline?.Invoke(text))
            .FirstOrDefault(content => content is not null);

    private static PluginRecoveryRepresentation? ToRecovery(ExchangePluginRecoveryRepresentation? fallback)
        => fallback is null ? null : PluginRecoveryRepresentation.Create(
            fallback.Label, fallback.PlainText, fallback.PreviewAssetId, fallback.ExtensionData);

    private sealed class MutableNode
    {
        private MutableNode(DocumentNode source) { Source = source; }
        public DocumentNode Source { get; }
        public bool IsPage => Source.IsPage;
        public List<MutableNode> Children { get; } = [];
        public List<DocumentBlock> Blocks { get; } = [];
        public static MutableNode Chapter(string title) => new(DocumentNode.Chapter(title));
        public static MutableNode Page(string title) => new(DocumentNode.PageNode(title));
        public DocumentNode Freeze() => Source.WithTree(
            Children.Select(child => child.Freeze()),
            IsPage
                ? Source.Page!.WithBlocks(
                    Blocks.Count == 0 ? [DomainParagraphBlock.FromText(string.Empty)] : Blocks)
                : null);
    }
}
