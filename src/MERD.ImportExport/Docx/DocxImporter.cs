using System.Security.Cryptography;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using W = DocumentFormat.OpenXml.Wordprocessing;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Validation;

namespace MERD.ImportExport.Docx;

public sealed class DocxImporter : IDocumentImporter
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

        var project = new MerdProject
        {
            Document = new MerdDocument
            {
                Title = ImportSafety.DocumentTitleFromPath(path),
                Nodes = []
            }
        };

        var currentChapter = DocumentNode.Chapter(project.Document.Title);
        var currentPage = DocumentNode.PageNode("Document");
        currentPage.Page!.Blocks.Clear();
        currentChapter.Children.Add(currentPage);
        project.Document.Nodes.Add(currentChapter);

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
                        currentChapter = DocumentNode.Chapter(text);
                        currentPage = DocumentNode.PageNode(text);
                        currentPage.Page!.Blocks.Clear();
                        currentChapter.Children.Add(currentPage);
                        project.Document.Nodes.Add(currentChapter);
                    }
                    else if (IsHeading(styleId, 2) && text.Length != 0)
                    {
                        var section = DocumentNode.Chapter(text);
                        currentPage = DocumentNode.PageNode(text);
                        currentPage.Page!.Blocks.Clear();
                        section.Children.Add(currentPage);
                        currentChapter.Children.Add(section);
                    }
                    else
                    {
                        var block = ConvertParagraph(paragraph, styleId);
                        currentPage.Page!.Blocks.Add(block);
                        ImportImages(paragraph, mainPart, project, currentPage.Page, cancellationToken);
                    }
                    break;
                case W.Table table:
                    foreach (var row in table.Elements<W.TableRow>())
                    {
                        var cells = row.Elements<W.TableCell>().Select(cell => cell.InnerText.Trim());
                        currentPage.Page!.Blocks.Add(ParagraphBlock.FromText(string.Join("\t", cells)));
                    }
                    break;
            }
        }

        RemoveEmptyPlaceholderRoots(project.Document);
        foreach (var page in project.Document.Traverse().Where(node => node.IsPage).Select(node => node.Page!))
        {
            if (page.Blocks.Count == 0)
            {
                page.Blocks.Add(ParagraphBlock.FromText(string.Empty));
            }
        }

        return Task.FromResult(project);
    }


    private static void RemoveEmptyPlaceholderRoots(MerdDocument document)
    {
        if (document.Nodes.Count <= 1)
        {
            return;
        }

        document.Nodes.RemoveAll(node => IsEmpty(node));
        if (document.Nodes.Count == 0)
        {
            var chapter = DocumentNode.Chapter(document.Title);
            chapter.Children.Add(DocumentNode.PageNode("Document"));
            document.Nodes.Add(chapter);
        }
    }

    private static bool IsEmpty(DocumentNode node)
    {
        if (node.IsPage)
        {
            return node.Page is null || node.Page.Blocks.Count == 0;
        }

        return node.Children.Count == 0 || node.Children.All(IsEmpty);
    }

    private static ParagraphBlock ConvertParagraph(W.Paragraph paragraph, string styleId)
    {
        var role = IsHeading(styleId, 3) ? ParagraphRole.Heading2 : ParagraphRole.Normal;
        var block = new ParagraphBlock
        {
            Role = role,
            Runs = []
        };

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

            block.Runs.Add(new InlineRun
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

        if (block.Runs.Count == 0)
        {
            block.Runs.Add(new InlineRun());
        }

        var justification = paragraph.ParagraphProperties?.Justification?.Val?.Value;
        block.Style.Alignment = justification is null
            ? ParagraphAlignment.Left
            : justification.Value == W.JustificationValues.Center
                ? ParagraphAlignment.Center
                : justification.Value == W.JustificationValues.Right
                    ? ParagraphAlignment.Right
                    : justification.Value == W.JustificationValues.Both
                        ? ParagraphAlignment.Justify
                        : ParagraphAlignment.Left;

        return block;
    }


    private static bool IsUnderlined(W.RunProperties? properties)
    {
        var value = properties?.Underline?.Val?.Value;
        return value is not null && value != W.UnderlineValues.None;
    }

    private static void ImportImages(
        W.Paragraph paragraph,
        MainDocumentPart mainPart,
        MerdProject project,
        PageContent page,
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
            var asset = new ProjectAsset
            {
                Id = Guid.NewGuid(),
                FileName = $"word-image-{project.Assets.Count + 1}{extension}",
                MediaType = imagePart.ContentType,
                Sha256 = Convert.ToHexString(SHA256.HashData(data)),
                Data = data
            };
            project.Assets.Add(asset.Id, asset);
            page.Blocks.Add(new ImageBlock { AssetId = asset.Id, AltText = asset.FileName });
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
}
