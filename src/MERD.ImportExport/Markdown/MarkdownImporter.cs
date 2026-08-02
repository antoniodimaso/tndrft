using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Validation;

namespace MERD.ImportExport.Markdown;

public sealed partial class MarkdownImporter : IDocumentImporter
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".md", ".markdown"];

    public async Task<MerdProject> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        ImportSafety.ValidateSourceFile(path, ImportSafety.MaxTextDocumentBytes);
        var markdown = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var project = new MerdProject
        {
            Document = new MerdDocument
            {
                Title = ImportSafety.DocumentTitleFromPath(path),
                Nodes = []
            }
        };

        var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? Environment.CurrentDirectory;
        DocumentNode currentChapter = DocumentNode.Chapter(project.Document.Title);
        DocumentNode currentPage = DocumentNode.PageNode("Document");
        currentChapter.Children.Add(currentPage);
        project.Document.Nodes.Add(currentChapter);
        currentPage.Page!.Blocks.Clear();

        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var paragraph = new List<string>();
        var listItems = new List<string>();
        var listOrdered = false;
        var inMath = false;
        var mathBuffer = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count == 0)
            {
                return;
            }

            var text = string.Join(" ", paragraph).Trim();
            if (text.Length != 0)
            {
                currentPage.Page!.Blocks.Add(new ParagraphBlock
                {
                    Runs = MarkdownInlineParser.Parse(text)
                });
            }
            paragraph.Clear();
        }

        void FlushList()
        {
            if (listItems.Count == 0)
            {
                return;
            }

            currentPage.Page!.Blocks.Add(new ListBlock
            {
                Ordered = listOrdered,
                Items = listItems.Select(item => new ListItemContent
                {
                    Runs = MarkdownInlineParser.Parse(item)
                }).ToList()
            });
            listItems.Clear();
        }

        foreach (var rawLine in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = rawLine.TrimEnd();

            if (inMath)
            {
                if (line.Trim() == "$$")
                {
                    currentPage.Page!.Blocks.Add(new MathBlock { Latex = string.Join(Environment.NewLine, mathBuffer).Trim() });
                    mathBuffer.Clear();
                    inMath = false;
                }
                else
                {
                    mathBuffer.Add(rawLine);
                }
                continue;
            }

            if (line.Trim() == "$$")
            {
                FlushParagraph();
                FlushList();
                inMath = true;
                continue;
            }

            var singleLineMath = SingleLineMathRegex().Match(line.Trim());
            if (singleLineMath.Success)
            {
                FlushParagraph();
                FlushList();
                currentPage.Page!.Blocks.Add(new MathBlock { Latex = singleLineMath.Groups[1].Value.Trim() });
                continue;
            }

            var heading = HeadingRegex().Match(line);
            if (heading.Success)
            {
                FlushParagraph();
                FlushList();
                var level = heading.Groups[1].Value.Length;
                var title = heading.Groups[2].Value.Trim();
                if (level == 1)
                {
                    currentChapter = DocumentNode.Chapter(title);
                    currentPage = DocumentNode.PageNode(title);
                    currentChapter.Children.Add(currentPage);
                    currentPage.Page!.Blocks.Clear();
                    project.Document.Nodes.Add(currentChapter);
                }
                else if (level == 2)
                {
                    var section = DocumentNode.Chapter(title);
                    currentPage = DocumentNode.PageNode(title);
                    currentPage.Page!.Blocks.Clear();
                    section.Children.Add(currentPage);
                    currentChapter.Children.Add(section);
                }
                else
                {
                    currentPage.Page!.Blocks.Add(new ParagraphBlock
                    {
                        Role = level == 3 ? ParagraphRole.Heading2 : ParagraphRole.Heading3,
                        Runs = MarkdownInlineParser.Parse(title)
                    });
                }
                continue;
            }

            var image = ImageRegex().Match(line.Trim());
            if (image.Success)
            {
                FlushParagraph();
                FlushList();
                var imagePath = Uri.UnescapeDataString(image.Groups[2].Value.Trim());
                if (ImportSafety.TryResolveContainedFile(baseDirectory, imagePath, out var fullImagePath))
                {
                    ImportSafety.ValidateSourceFile(fullImagePath, DomainRules.MaxAssetBytes);
                    var data = await File.ReadAllBytesAsync(fullImagePath, cancellationToken).ConfigureAwait(false);
                    var asset = new ProjectAsset
                    {
                        Id = Guid.NewGuid(),
                        FileName = Path.GetFileName(fullImagePath),
                        MediaType = GetMediaType(fullImagePath),
                        Sha256 = Convert.ToHexString(SHA256.HashData(data)),
                        Data = data
                    };
                    project.Assets.Add(asset.Id, asset);
                    currentPage.Page!.Blocks.Add(new ImageBlock
                    {
                        AssetId = asset.Id,
                        AltText = image.Groups[1].Value,
                        Caption = image.Groups[1].Value
                    });
                }
                else
                {
                    currentPage.Page!.Blocks.Add(ParagraphBlock.FromText($"[Image not found: {imagePath}]"));
                }
                continue;
            }

            var ordered = OrderedListRegex().Match(line);
            var unordered = UnorderedListRegex().Match(line);
            if (ordered.Success || unordered.Success)
            {
                FlushParagraph();
                var isOrdered = ordered.Success;
                if (listItems.Count != 0 && listOrdered != isOrdered)
                {
                    FlushList();
                }
                listOrdered = isOrdered;
                listItems.Add((isOrdered ? ordered : unordered).Groups[1].Value.Trim());
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                FlushParagraph();
                FlushList();
                continue;
            }

            paragraph.Add(line.Trim());
        }

        FlushParagraph();
        FlushList();
        if (inMath && mathBuffer.Count != 0)
        {
            currentPage.Page!.Blocks.Add(new MathBlock { Latex = string.Join(Environment.NewLine, mathBuffer).Trim() });
        }

        RemoveEmptyPlaceholderRoots(project.Document);
        foreach (var page in project.Document.Traverse().Where(node => node.IsPage).Select(node => node.Page!))
        {
            if (page.Blocks.Count == 0)
            {
                page.Blocks.Add(ParagraphBlock.FromText(string.Empty));
            }
        }

        return project;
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

    private static string GetMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        _ => "application/octet-stream"
    };

    [GeneratedRegex("^\\$\\$(.+?)\\$\\$$", RegexOptions.CultureInvariant)]
    private static partial Regex SingleLineMathRegex();

    [GeneratedRegex("^(#{1,6})\\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex("^!\\[([^]]*)\\]\\(([^)]+)\\)$", RegexOptions.CultureInvariant)]
    private static partial Regex ImageRegex();

    [GeneratedRegex("^\\s*\\d+[.)]\\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex OrderedListRegex();

    [GeneratedRegex("^\\s*[-+*]\\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex UnorderedListRegex();
}
