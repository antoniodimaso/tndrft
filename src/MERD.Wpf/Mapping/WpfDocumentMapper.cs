using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using PageContent = MERD.Domain.Documents.PageContent;
using MERD.Domain.Styling;
using MERD.Wpf.Controls;
using DomainListBlock = MERD.Domain.Blocks.ListBlock;
using WpfList = System.Windows.Documents.List;

namespace MERD.Wpf.Mapping;

public sealed class WpfDocumentMapper(IMessageService messages)
{
    private const double DipPerPoint = 96d / 72d;
    private const double DipPerMillimetre = 96d / 25.4d;

    public FlowDocument ToFlowDocument(
        PageContent page,
        MerdProject project,
        EventHandler changedHandler,
        EventHandler deleteHandler)
    {
        var document = new FlowDocument
        {
            PageWidth = page.Settings.WidthMm * DipPerMillimetre,
            PageHeight = page.Settings.HeightMm * DipPerMillimetre,
            PagePadding = new Thickness(0),
            ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily(project.Document.Settings.DefaultFontFamily),
            FontSize = project.Document.Settings.DefaultFontSizePt * DipPerPoint,
            Foreground = Brushes.Black,
            Background = Brushes.Transparent
        };

        document.Blocks.Clear();
        foreach (var block in page.Blocks)
        {
            document.Blocks.Add(ToWpfBlock(block, project, changedHandler, deleteHandler));
        }

        if (document.Blocks.Count == 0)
        {
            document.Blocks.Add(new Paragraph(new Run(string.Empty)));
        }

        return document;
    }

    public List<DocumentBlock> FromFlowDocument(FlowDocument document)
    {
        var blocks = new List<DocumentBlock>();
        foreach (var block in document.Blocks)
        {
            ExtractBlock(block, blocks);
        }

        return blocks.Count == 0 ? [ParagraphBlock.FromText(string.Empty)] : blocks;
    }

    private Block ToWpfBlock(
        DocumentBlock block,
        MerdProject project,
        EventHandler changedHandler,
        EventHandler deleteHandler)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                return ToParagraph(paragraph);
            case DomainListBlock list:
                return ToList(list);
            case ImageBlock image:
                return WrapControl(new ImageBlockControl(image, project.FindAsset(image.AssetId)), changedHandler, deleteHandler);
            case MathBlock math:
                return WrapControl(new MathBlockControl(math, messages), changedHandler, deleteHandler);
            case DrawingBlock drawing:
                return WrapControl(new DrawingBlockControl(drawing), changedHandler, deleteHandler);
            case HorizontalRuleBlock rule:
                return WrapControl(new HorizontalRuleControl(rule), changedHandler, deleteHandler);
            default:
                return new Paragraph(new Run($"[Unsupported block: {block.Kind}]"));
        }
    }

    private static Paragraph ToParagraph(ParagraphBlock source)
    {
        var paragraph = new Paragraph
        {
            Tag = source.Role.ToString(),
            TextAlignment = ToTextAlignment(source.Style.Alignment),
            Margin = new Thickness(
                source.Style.LeftIndentMm * DipPerMillimetre,
                source.Style.SpaceBeforePt * DipPerPoint,
                source.Style.RightIndentMm * DipPerMillimetre,
                source.Style.SpaceAfterPt * DipPerPoint),
            TextIndent = source.Style.FirstLineIndentMm * DipPerMillimetre
        };

        ApplyRoleDefaults(paragraph, source.Role);
        paragraph.Inlines.Clear();
        foreach (var run in source.Runs)
        {
            var wpfRun = new Run(run.Text);
            ApplyStyle(wpfRun, GetEffectiveStyle(run.Style, source.Role));
            paragraph.Inlines.Add(wpfRun);
        }

        if (paragraph.Inlines.Count == 0)
        {
            paragraph.Inlines.Add(new Run(string.Empty));
        }

        return paragraph;
    }

    private static WpfList ToList(DomainListBlock source)
    {
        var list = new WpfList
        {
            MarkerStyle = source.Ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            StartIndex = source.StartIndex,
            Margin = new Thickness(18, 4, 0, 6)
        };

        foreach (var item in source.Items)
        {
            var paragraph = new Paragraph
            {
                TextAlignment = ToTextAlignment(item.Style.Alignment),
                Margin = new Thickness(0, 0, 0, 2)
            };
            foreach (var run in item.Runs)
            {
                var wpfRun = new Run(run.Text);
                ApplyStyle(wpfRun, run.Style);
                paragraph.Inlines.Add(wpfRun);
            }
            list.ListItems.Add(new ListItem(paragraph));
        }

        if (list.ListItems.Count == 0)
        {
            list.ListItems.Add(new ListItem(new Paragraph(new Run(string.Empty))));
        }

        return list;
    }

    private static BlockUIContainer WrapControl(
        FrameworkElement control,
        EventHandler changedHandler,
        EventHandler deleteHandler)
    {
        if (control is IDocumentBlockControl blockControl)
        {
            blockControl.Changed += changedHandler;
            blockControl.DeleteRequested += deleteHandler;
        }

        return new BlockUIContainer(control)
        {
            Margin = new Thickness(0),
            TextAlignment = TextAlignment.Center
        };
    }

    private static void ExtractBlock(Block block, ICollection<DocumentBlock> destination)
    {
        switch (block)
        {
            case Paragraph paragraph:
                destination.Add(FromParagraph(paragraph));
                break;
            case WpfList list:
                destination.Add(FromList(list));
                break;
            case BlockUIContainer container when container.Child is IDocumentBlockControl control:
                destination.Add(control.ToDomainBlock());
                break;
            case Section section:
                foreach (var child in section.Blocks)
                {
                    ExtractBlock(child, destination);
                }
                break;
            case Table table:
                foreach (var rowGroup in table.RowGroups)
                {
                    foreach (var row in rowGroup.Rows)
                    {
                        var text = string.Join("\t", row.Cells.Select(cell => new TextRange(cell.ContentStart, cell.ContentEnd).Text.Trim()));
                        destination.Add(ParagraphBlock.FromText(text));
                    }
                }
                break;
        }
    }

    private static ParagraphBlock FromParagraph(Paragraph paragraph)
    {
        var block = new ParagraphBlock
        {
            Role = ParseRole(paragraph.Tag),
            Style = new ParagraphStyle
            {
                Alignment = FromTextAlignment(paragraph.TextAlignment),
                SpaceBeforePt = paragraph.Margin.Top / DipPerPoint,
                SpaceAfterPt = paragraph.Margin.Bottom / DipPerPoint,
                LeftIndentMm = paragraph.Margin.Left / DipPerMillimetre,
                RightIndentMm = paragraph.Margin.Right / DipPerMillimetre,
                FirstLineIndentMm = paragraph.TextIndent / DipPerMillimetre,
                LineSpacing = paragraph.FontSize > 0 && !double.IsNaN(paragraph.LineHeight)
                    ? paragraph.LineHeight / paragraph.FontSize
                    : 1.15d
            },
            Runs = []
        };

        foreach (var inline in paragraph.Inlines)
        {
            ExtractInline(inline, block.Runs);
        }

        MergeAdjacentRuns(block.Runs);
        if (block.Runs.Count == 0)
        {
            block.Runs.Add(new InlineRun());
        }

        return block;
    }

    private static DomainListBlock FromList(WpfList list)
    {
        var block = new DomainListBlock
        {
            Ordered = list.MarkerStyle is TextMarkerStyle.Decimal or TextMarkerStyle.LowerLatin or TextMarkerStyle.UpperLatin or TextMarkerStyle.LowerRoman or TextMarkerStyle.UpperRoman,
            StartIndex = list.StartIndex,
            Items = []
        };

        foreach (var item in list.ListItems)
        {
            var runs = new List<InlineRun>();
            foreach (var child in item.Blocks.OfType<Paragraph>())
            {
                foreach (var inline in child.Inlines)
                {
                    ExtractInline(inline, runs);
                }
            }
            MergeAdjacentRuns(runs);
            block.Items.Add(new ListItemContent { Runs = runs.Count == 0 ? [new InlineRun()] : runs });
        }

        return block;
    }

    private static void ExtractInline(Inline inline, ICollection<InlineRun> destination)
    {
        switch (inline)
        {
            case Run run:
                destination.Add(new InlineRun { Text = run.Text, Style = ReadStyle(run) });
                break;
            case LineBreak:
                destination.Add(new InlineRun { Text = Environment.NewLine, Style = ReadStyle(inline) });
                break;
            case Span span:
                foreach (var child in span.Inlines)
                {
                    ExtractInline(child, destination);
                }
                break;
            case InlineUIContainer:
                destination.Add(new InlineRun { Text = "[embedded object]", Style = ReadStyle(inline) });
                break;
        }
    }

    private static TextStyle ReadStyle(Inline element)
    {
        var foreground = element.Foreground as SolidColorBrush;
        var background = element.Background as SolidColorBrush;
        var decorations = element.TextDecorations;
        return new TextStyle
        {
            FontFamily = element.FontFamily?.Source ?? TextStyle.DefaultFontFamily,
            FontSizePt = element.FontSize > 0 ? element.FontSize / DipPerPoint : TextStyle.DefaultFontSizePt,
            ForegroundHex = foreground is null ? "#FF000000" : ToHex(foreground.Color),
            HighlightHex = background is null || background.Color.A == 0 ? null : ToHex(background.Color),
            Bold = element.FontWeight.ToOpenTypeWeight() >= 600,
            Italic = element.FontStyle == FontStyles.Italic || element.FontStyle == FontStyles.Oblique,
            Underline = decorations?.Any(decoration => decoration.Location == TextDecorationLocation.Underline) == true,
            Strikethrough = decorations?.Any(decoration => decoration.Location == TextDecorationLocation.Strikethrough) == true,
            Superscript = element.BaselineAlignment == BaselineAlignment.Superscript,
            Subscript = element.BaselineAlignment == BaselineAlignment.Subscript
        };
    }

    private static void ApplyStyle(Inline element, TextStyle style)
    {
        element.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(style.FontFamily) ? TextStyle.DefaultFontFamily : style.FontFamily);
        element.FontSize = Math.Clamp(style.FontSizePt, 4d, 200d) * DipPerPoint;
        element.Foreground = ParseBrush(style.ForegroundHex, Brushes.Black);
        element.Background = style.HighlightHex is null ? Brushes.Transparent : ParseBrush(style.HighlightHex, Brushes.Transparent);
        element.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
        element.FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal;

        var decorations = new TextDecorationCollection();
        if (style.Underline)
        {
            decorations.Add(TextDecorations.Underline[0]);
        }
        if (style.Strikethrough)
        {
            decorations.Add(TextDecorations.Strikethrough[0]);
        }
        element.TextDecorations = decorations;
        element.BaselineAlignment = style.Superscript
            ? BaselineAlignment.Superscript
            : style.Subscript
                ? BaselineAlignment.Subscript
                : BaselineAlignment.Baseline;
    }


    private static TextStyle GetEffectiveStyle(TextStyle source, ParagraphRole role)
    {
        var style = source.Clone();
        var hasDefaultSize = Math.Abs(style.FontSizePt - TextStyle.DefaultFontSizePt) < 0.01d;
        var hasDefaultFamily = string.Equals(style.FontFamily, TextStyle.DefaultFontFamily, StringComparison.OrdinalIgnoreCase);

        switch (role)
        {
            case ParagraphRole.Title when hasDefaultSize:
                style.FontSizePt = 24d;
                style.Bold = true;
                break;
            case ParagraphRole.Heading1 when hasDefaultSize:
                style.FontSizePt = 18d;
                style.Bold = true;
                break;
            case ParagraphRole.Heading2 when hasDefaultSize:
                style.FontSizePt = 15d;
                style.Bold = true;
                break;
            case ParagraphRole.Heading3 when hasDefaultSize:
                style.FontSizePt = 12.5d;
                style.Bold = true;
                break;
            case ParagraphRole.Quote:
                style.Italic = true;
                break;
            case ParagraphRole.Code when hasDefaultFamily:
                style.FontFamily = "Cascadia Mono";
                break;
            case ParagraphRole.Caption when hasDefaultSize:
                style.FontSizePt = 9d;
                style.Italic = true;
                break;
        }

        return style;
    }

    private static void ApplyRoleDefaults(Paragraph paragraph, ParagraphRole role)
    {
        switch (role)
        {
            case ParagraphRole.Title:
                paragraph.FontSize = 24 * DipPerPoint;
                paragraph.FontWeight = FontWeights.Bold;
                paragraph.TextAlignment = TextAlignment.Center;
                paragraph.Margin = new Thickness(0, 0, 0, 18);
                break;
            case ParagraphRole.Heading1:
                paragraph.FontSize = 18 * DipPerPoint;
                paragraph.FontWeight = FontWeights.Bold;
                paragraph.Margin = new Thickness(0, 14, 0, 8);
                break;
            case ParagraphRole.Heading2:
                paragraph.FontSize = 15 * DipPerPoint;
                paragraph.FontWeight = FontWeights.Bold;
                paragraph.Margin = new Thickness(0, 10, 0, 6);
                break;
            case ParagraphRole.Heading3:
                paragraph.FontSize = 12.5 * DipPerPoint;
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.Margin = new Thickness(0, 8, 0, 4);
                break;
            case ParagraphRole.Quote:
                paragraph.Margin = new Thickness(18, 4, 6, 8);
                paragraph.FontStyle = FontStyles.Italic;
                break;
            case ParagraphRole.Code:
                paragraph.FontFamily = new FontFamily("Cascadia Mono");
                paragraph.Background = new SolidColorBrush(Color.FromRgb(245, 245, 245));
                paragraph.Padding = new Thickness(8);
                break;
            case ParagraphRole.Caption:
                paragraph.FontSize = 9 * DipPerPoint;
                paragraph.FontStyle = FontStyles.Italic;
                paragraph.TextAlignment = TextAlignment.Center;
                break;
        }
    }

    private static ParagraphRole ParseRole(object? value)
        => Enum.TryParse<ParagraphRole>(value?.ToString(), out var role) ? role : ParagraphRole.Normal;

    private static void MergeAdjacentRuns(List<InlineRun> runs)
    {
        for (var index = runs.Count - 1; index > 0; index--)
        {
            if (StylesEqual(runs[index - 1].Style, runs[index].Style))
            {
                runs[index - 1].Text += runs[index].Text;
                runs.RemoveAt(index);
            }
        }
    }

    private static bool StylesEqual(TextStyle left, TextStyle right)
        => left.FontFamily == right.FontFamily
            && Math.Abs(left.FontSizePt - right.FontSizePt) < 0.01
            && left.ForegroundHex == right.ForegroundHex
            && left.HighlightHex == right.HighlightHex
            && left.Bold == right.Bold
            && left.Italic == right.Italic
            && left.Underline == right.Underline
            && left.Strikethrough == right.Strikethrough
            && left.Superscript == right.Superscript
            && left.Subscript == right.Subscript;

    private static TextAlignment ToTextAlignment(ParagraphAlignment alignment) => alignment switch
    {
        ParagraphAlignment.Center => TextAlignment.Center,
        ParagraphAlignment.Right => TextAlignment.Right,
        ParagraphAlignment.Justify => TextAlignment.Justify,
        _ => TextAlignment.Left
    };

    private static ParagraphAlignment FromTextAlignment(TextAlignment alignment) => alignment switch
    {
        TextAlignment.Center => ParagraphAlignment.Center,
        TextAlignment.Right => ParagraphAlignment.Right,
        TextAlignment.Justify => ParagraphAlignment.Justify,
        _ => ParagraphAlignment.Left
    };

    private static Brush ParseBrush(string value, Brush fallback)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
        catch
        {
            return fallback;
        }
    }

    private static string ToHex(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
}
