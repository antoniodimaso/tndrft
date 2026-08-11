using System.Security.Cryptography;
using System.Collections.Immutable;
using DocumentFormat.OpenXml.Packaging;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Validation;
using A = DocumentFormat.OpenXml.Drawing;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace MERD.ImportExport.Docx;

public sealed class DocxImporter : IDocumentImporter, IBackgroundDocumentConverter
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".docx"];

    public Task<MerdProject> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ImportSafety.ValidateZipContainer(path);
        using var document = WordprocessingDocument.Open(path, false);
        var mainPart = document.MainDocumentPart ?? throw new InvalidDataException("The Word document has no main document part.");
        var wordDocument = mainPart.Document ?? throw new InvalidDataException("The Word document has no document root.");
        var body = wordDocument.Body ?? throw new InvalidDataException("The Word document has no body.");

        var title = ImportSafety.DocumentTitleFromPath(path);
        var roots = new List<MutableNode>();
        var assets = ImmutableDictionary.CreateBuilder<Guid, ProjectAsset>();
        var currentChapter = MutableNode.Chapter(title);
        var currentPage = MutableNode.Page("Document");
        currentChapter.Children.Add(currentPage);
        roots.Add(currentChapter);

        foreach (var element in body.ChildElements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (element)
            {
                case W.Paragraph paragraph:
                    var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? string.Empty;
                    var text = paragraph.InnerText.Trim();
                    if (IsHeading(styleId, 1) && text.Length != 0)
                    {
                        currentChapter = MutableNode.Chapter(text);
                        currentPage = MutableNode.Page(text);
                        currentChapter.Children.Add(currentPage);
                        roots.Add(currentChapter);
                    }
                    else if (IsHeading(styleId, 2) && text.Length != 0)
                    {
                        var section = MutableNode.Chapter(text);
                        currentPage = MutableNode.Page(text);
                        section.Children.Add(currentPage);
                        currentChapter.Children.Add(section);
                    }
                    else
                    {
                        var block = ConvertParagraph(paragraph, styleId);
                        currentPage.Blocks.Add(block);
                        ImportImages(paragraph, mainPart, assets, currentPage.Blocks, cancellationToken);
                    }
                    break;
                case W.Table table:
                    foreach (var row in table.Elements<W.TableRow>())
                    {
                        var cells = row.Elements<W.TableCell>().Select(cell => cell.InnerText.Trim());
                        currentPage.Blocks.Add(ParagraphBlock.FromText(string.Join("\t", cells)));
                    }
                    break;
            }
        }

        RemoveEmptyPlaceholderRoots(roots, title);
        var project = new MerdProject
        {
            Document = new MerdDocument { Title = title, Nodes = roots.Select(node => node.Freeze()).ToImmutableArray() },
            Assets = assets.ToImmutable()
        };
        return Task.FromResult(project);
    }


    private static void RemoveEmptyPlaceholderRoots(List<MutableNode> roots, string title)
    {
        if (roots.Count <= 1)
        {
            return;
        }

        roots.RemoveAll(node => IsEmpty(node));
        if (roots.Count == 0)
        {
            var chapter = MutableNode.Chapter(title);
            chapter.Children.Add(MutableNode.Page("Document"));
            roots.Add(chapter);
        }
    }

    private static bool IsEmpty(MutableNode node)
    {
        if (node.IsPage)
        {
            return node.Blocks.Count == 0;
        }

        return node.Children.Count == 0 || node.Children.All(IsEmpty);
    }

    private static ParagraphBlock ConvertParagraph(W.Paragraph paragraph, string styleId)
    {
        var role = IsHeading(styleId, 3) ? ParagraphRole.Heading2 : ParagraphRole.Normal;
        var runs = new List<InlineRun>();

        foreach (var run in paragraph.Elements<W.Run>())
        {
            var text = string.Concat(run.ChildElements.Select(child => child switch
            {
                W.Text value => value.Text,
                W.TabChar => "\t",
                W.Break => Environment.NewLine,
                _ => string.Empty
            }));

            if (text.Length == 0)
            {
                continue;
            }

            var properties = run.RunProperties;
            var color = properties?.Color?.Val?.Value;
            var sizeHalfPoints = properties?.FontSize?.Val?.Value;
            var fontSize = double.TryParse(sizeHalfPoints, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var halfPoints)
                ? halfPoints / 2d
                : TextStyle.DefaultFontSizePt;

            runs.Add(new InlineRun
            {
                Text = text,
                Style = new TextStyle
                {
                    FontFamily = properties?.RunFonts?.Ascii?.Value ?? TextStyle.DefaultFontFamily,
                    FontSizePt = fontSize,
                    ForegroundHex = NormalizeColor(color),
                    Bold = properties?.Bold is not null,
                    Italic = properties?.Italic is not null,
                    Underline = IsUnderlined(properties),
                    Strikethrough = properties?.Strike is not null
                }
            });
        }

        if (runs.Count == 0) runs.Add(new InlineRun());

        var justification = paragraph.ParagraphProperties?.Justification?.Val?.Value;
        var alignment = justification is null
            ? ParagraphAlignment.Left
            : justification.Value == W.JustificationValues.Center
                ? ParagraphAlignment.Center
                : justification.Value == W.JustificationValues.Right
                    ? ParagraphAlignment.Right
                    : justification.Value == W.JustificationValues.Both
                        ? ParagraphAlignment.Justify
                        : ParagraphAlignment.Left;

        return new ParagraphBlock
        {
            Role = role,
            Runs = runs.ToImmutableArray(),
            Style = new ParagraphStyle { Alignment = alignment }
        };
    }


    private static bool IsUnderlined(W.RunProperties? properties)
    {
        var value = properties?.Underline?.Val?.Value;
        return value is not null && value != W.UnderlineValues.None;
    }

    private static void ImportImages(
        W.Paragraph paragraph,
        MainDocumentPart mainPart,
        ImmutableDictionary<Guid, ProjectAsset>.Builder assets,
        List<DocumentBlock> blocks,
        CancellationToken cancellationToken)
    {
        foreach (var blip in paragraph.Descendants<A.Blip>())
        {
            var relationshipId = blip.Embed?.Value;
            if (string.IsNullOrWhiteSpace(relationshipId))
            {
                continue;
            }

            if (mainPart.GetPartById(relationshipId) is not ImagePart imagePart)
            {
                continue;
            }

            using var stream = imagePart.GetStream(FileMode.Open, FileAccess.Read);
            var data = ImportSafety.ReadStreamLimited(stream, DomainRules.MaxAssetBytes, cancellationToken);
            var extension = imagePart.ContentType switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "image/bmp" => ".bmp",
                _ => ".bin"
            };
            var asset = ProjectAsset.FromOwnedBytes(
                Guid.NewGuid(),
                $"word-image-{assets.Count + 1}{extension}",
                imagePart.ContentType,
                data);
            assets.Add(asset.Id, asset);
            blocks.Add(BuiltInPluginContent.Image(asset.Id, asset.FileName));
        }
    }

    private static bool IsHeading(string styleId, int level)
        => styleId.Equals($"Heading{level}", StringComparison.OrdinalIgnoreCase)
            || styleId.Equals($"Titolo{level}", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return "#FF000000";
        }

        var hex = value.TrimStart('#');
        return hex.Length == 6 ? "#FF" + hex.ToUpperInvariant() : "#FF000000";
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
                Blocks = (Blocks.Count == 0 ? [ParagraphBlock.FromText(string.Empty)] : Blocks).ToImmutableArray()
            } : null
        };
    }
}
