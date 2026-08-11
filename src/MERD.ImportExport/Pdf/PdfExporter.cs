using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MERD.ImportExport.Pdf;

public sealed class PdfExporter : IDocumentExporter, IDocumentExportAnalyzer, IBackgroundDocumentConverter
{
    private const string PortableFontFamily = "Lato";
    private static readonly object FontRegistrationLock = new();
    private static bool _fontsRegistered;

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".pdf"];

    public IReadOnlyList<DocumentExportWarning> Analyze(MerdProject project)
    {
        var blocks = project.Document.Traverse()
            .Where(node => node.Page is not null)
            .SelectMany(node => node.Page!.Blocks)
            .SelectMany(TraverseBlocks)
            .ToArray();
        var runs = blocks
            .SelectMany(block => block switch
            {
                ParagraphBlock paragraph => paragraph.Runs,
                ListBlock list => list.Items.SelectMany(item => item.Runs),
                _ => []
            })
            .ToArray();
        var warnings = new List<DocumentExportWarning>();

        if (blocks.OfType<MathBlock>().Any()
            || blocks.OfType<PluginBlock>().Any(block => BuiltInPluginContent.Is(block, BuiltInPluginContent.MathPluginId, "formula"))
            || runs.Any(run => run.IsMath
                || run.PluginContent is { } inline && string.Equals(inline.PluginId, BuiltInPluginContent.MathPluginId, StringComparison.Ordinal)))
        {
            warnings.Add(new("pdf.math-source", "Equations are exported as LaTeX source."));
        }

        if (blocks.OfType<PluginBlock>().Any() || runs.Any(run => run.PluginContent is not null))
        {
            warnings.Add(new("pdf.plugin-fallback", "Plug-in content is exported using its preview or fallback."));
        }

        if (project.Document.PluginStates.Count > 0)
        {
            warnings.Add(new("pdf.plugin-state", "Plug-in document state is not included."));
        }

        if (!string.Equals(project.Document.Settings.DefaultFontFamily, PortableFontFamily, StringComparison.OrdinalIgnoreCase)
            || runs.Any(run => !string.Equals(run.Style.FontFamily, PortableFontFamily, StringComparison.OrdinalIgnoreCase)))
        {
            warnings.Add(new("pdf.font-substitution", $"Fonts are replaced with the bundled {PortableFontFamily} family."));
        }

        return warnings;
    }

    public Task ExportAsync(MerdProject project, string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        QuestPDF.Settings.License = LicenseType.Community;
        EnsurePortableFonts();

        var pages = project.Document.Traverse()
            .Where(node => node.IsPage && node.Page is not null)
            .ToArray();

        var document = Document.Create(container =>
        {
            foreach (var node in pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ComposePage(container, node, project);
            }
        });

        document.GeneratePdf(path);
        return Task.CompletedTask;
    }

    private static void ComposePage(IDocumentContainer container, DocumentNode node, MerdProject project)
    {
        var pageContent = node.Page!;
        container.Page(page =>
        {
            page.Size((float)pageContent.Settings.WidthMm, (float)pageContent.Settings.HeightMm, Unit.Millimetre);
            page.MarginTop((float)pageContent.Settings.MarginTopMm, Unit.Millimetre);
            page.MarginRight((float)pageContent.Settings.MarginRightMm, Unit.Millimetre);
            page.MarginBottom((float)pageContent.Settings.MarginBottomMm, Unit.Millimetre);
            page.MarginLeft((float)pageContent.Settings.MarginLeftMm, Unit.Millimetre);
            page.PageColor(ToQuestColor(pageContent.Settings.BackgroundHex));
            page.DefaultTextStyle(style => style
                .FontFamily(PortableFontFamily)
                .FontSize((float)project.Document.Settings.DefaultFontSizePt));

            page.Content().Column(column =>
            {
                column.Spacing(5, Unit.Millimetre);
                foreach (var block in pageContent.Blocks)
                {
                    ComposeBlock(column, block, project);
                }
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span(node.Title + " · ").FontSize(8).FontColor(Colors.Grey.Darken1);
                text.CurrentPageNumber().FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        });
    }

    private static void ComposeBlock(ColumnDescriptor column, DocumentBlock block, MerdProject project)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                var item = column.Item();
                item = paragraph.Style.Alignment switch
                {
                    ParagraphAlignment.Center => item.AlignCenter(),
                    ParagraphAlignment.Right => item.AlignRight(),
                    _ => item
                };
                item.Text(text => ComposeRuns(text, paragraph.Runs));
                break;

            case ListBlock list:
                column.Item().Column(listColumn =>
                {
                    listColumn.Spacing(2, Unit.Millimetre);
                    for (var index = 0; index < list.Items.Count; index++)
                    {
                        var itemIndex = index;
                        listColumn.Item().Row(row =>
                        {
                            row.ConstantItem(8, Unit.Millimetre)
                                .Text(list.Ordered ? $"{list.StartIndex + itemIndex}." : "•");
                            row.RelativeItem().Text(text => ComposeRuns(text, list.Items[itemIndex].Runs));
                        });
                    }
                });
                break;

            case ImageBlock image when project.FindAsset(image.AssetId) is { } asset:
                var imageContainer = column.Item();
                imageContainer = image.Alignment switch
                {
                    BlockAlignment.Left => imageContainer.AlignLeft(),
                    BlockAlignment.Right => imageContainer.AlignRight(),
                    _ => imageContainer.AlignCenter()
                };
                imageContainer
                    .Width((float)image.WidthMm, Unit.Millimetre)
                    .Height((float)image.HeightMm, Unit.Millimetre)
                    .Image(asset.Data.ToArray())
                    .FitArea();
                if (!string.IsNullOrWhiteSpace(image.Caption))
                {
                    column.Item().AlignCenter().Text(image.Caption).FontSize(9).Italic().FontColor(Colors.Grey.Darken1);
                }
                break;

            case MathBlock math:
                var mathItem = column.Item();
                mathItem = math.Alignment switch
                {
                    BlockAlignment.Left => mathItem.AlignLeft(),
                    BlockAlignment.Right => mathItem.AlignRight(),
                    _ => mathItem.AlignCenter()
                };
                mathItem
                    .Border(1)
                    .BorderColor(Colors.Grey.Lighten2)
                    .Background(Colors.Grey.Lighten4)
                    .Padding(8)
                    .Text($"$${math.Latex}$$")
                    .FontFamily(PortableFontFamily)
                    .FontSize(11);
                if (!string.IsNullOrWhiteSpace(math.Caption))
                {
                    column.Item().AlignCenter().Text(math.Caption).FontSize(9).Italic().FontColor(Colors.Grey.Darken1);
                }
                break;

            case DrawingBlock drawing:
                column.Item()
                    .AlignCenter()
                    .Width((float)drawing.WidthMm, Unit.Millimetre)
                    .Height((float)drawing.HeightMm, Unit.Millimetre)
                    .Svg(SvgDrawingRenderer.Render(drawing));
                if (!string.IsNullOrWhiteSpace(drawing.Caption))
                {
                    column.Item().AlignCenter().Text(drawing.Caption).FontSize(9).Italic().FontColor(Colors.Grey.Darken1);
                }
                break;

            case HorizontalRuleBlock rule:
                column.Item().LineHorizontal((float)rule.ThicknessPt).LineColor(ToQuestColor(rule.ColorHex));
                break;

            case DefinitionBlock definition:
                column.Item()
                    .Border(2)
                    .BorderColor("#7F1D1D")
                    .Column(definitionColumn =>
                    {
                        definitionColumn.Item()
                            .Background("#F8EAEA")
                            .BorderBottom(1)
                            .BorderColor("#7F1D1D")
                            .Padding(7)
                            .Text(definition.Term)
                            .Bold()
                            .FontColor("#7F1D1D");

                        definitionColumn.Item()
                            .Padding(9)
                            .Column(bodyColumn =>
                            {
                                bodyColumn.Spacing(3, Unit.Millimetre);
                                foreach (var nestedBlock in definition.Blocks)
                                {
                                    ComposeBlock(bodyColumn, nestedBlock, project);
                                }
                            });
                    });
                break;

            case PluginBlock plugin when BuiltInPluginContent.Is(plugin, BuiltInPluginContent.MathPluginId, "formula"):
                column.Item().AlignCenter()
                    .Border(1).BorderColor(Colors.Grey.Lighten2).Background(Colors.Grey.Lighten4).Padding(8)
                    .Text($"$${BuiltInPluginContent.Text(plugin, "latex")}$$")
                    .FontFamily(PortableFontFamily).FontSize(11);
                break;

            case PluginBlock plugin when BuiltInPluginContent.Is(plugin, BuiltInPluginContent.MediaPluginId, "image")
                                               && project.FindAsset(BuiltInPluginContent.AssetId(plugin)) is { } pluginImage:
                column.Item().AlignCenter().Image(pluginImage.Data.ToArray()).FitArea();
                if (plugin.Data["caption"]?.GetValue<string>() is { Length: > 0 } pluginCaption)
                    column.Item().AlignCenter().Text(pluginCaption).FontSize(9).Italic().FontColor(Colors.Grey.Darken1);
                break;

            case PluginBlock plugin when BuiltInPluginContent.Is(plugin, BuiltInPluginContent.CodePluginId, "code"):
                column.Item().Background(Colors.Grey.Lighten4).Padding(8)
                    .Text(BuiltInPluginContent.Text(plugin)).FontFamily(PortableFontFamily);
                break;

            case PluginBlock plugin when BuiltInPluginContent.Is(plugin, BuiltInPluginContent.DictionaryPluginId, "definition"):
                column.Item().Border(2).BorderColor("#7F1D1D").Padding(8).Column(content =>
                {
                    content.Item().Text(plugin.Data["term"]?.GetValue<string>() ?? plugin.Fallback?.Label ?? "Definition").Bold();
                    content.Item().Text(plugin.Fallback?.PlainText ?? string.Empty);
                });
                break;

            case PluginBlock plugin when BuiltInPluginContent.Is(plugin, BuiltInPluginContent.MediaPluginId, "canvas"):
                column.Item().Border(1).Padding(8).Text("MERD canvas drawing").Italic();
                break;

            case PluginBlock plugin:
                if (plugin.Fallback?.PreviewAssetId is Guid previewId
                    && project.FindAsset(previewId) is { } previewAsset
                    && previewAsset.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    column.Item().AlignCenter().Image(previewAsset.Data.ToArray()).FitWidth();
                }
                else
                {
                    column.Item()
                        .Border(1)
                        .BorderColor(Colors.Grey.Lighten1)
                        .Background(Colors.Grey.Lighten4)
                        .Padding(8)
                        .Column(content =>
                        {
                            content.Item().Text(plugin.Fallback?.Label ?? $"{plugin.PluginId}:{plugin.TypeId}").Bold();
                            content.Item().Text(plugin.Fallback?.PlainText ?? "Plug-in content unavailable.").FontColor(Colors.Grey.Darken1);
                        });
                }
                break;
        }
    }

    private static void ComposeRuns(TextDescriptor text, IEnumerable<InlineRun> runs)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is { } pluginInline)
            {
                if (string.Equals(pluginInline.PluginId, BuiltInPluginContent.MathPluginId, StringComparison.Ordinal)
                    && string.Equals(pluginInline.TypeId, "formula", StringComparison.Ordinal))
                {
                    text.Span($"${pluginInline.Data["latex"]?.GetValue<string>() ?? string.Empty}$")
                        .FontFamily(PortableFontFamily)
                        .FontSize((float)run.Style.FontSizePt)
                        .FontColor(ToQuestColor(run.Style.ForegroundHex));
                    continue;
                }
                text.Span(pluginInline.Fallback?.PlainText ?? $"[{pluginInline.PluginId}:{pluginInline.TypeId}]")
                    .FontColor(Colors.Grey.Darken1);
                continue;
            }

            if (run.IsMath)
            {
                text.Span($"${run.MathLatex}$")
                    .FontFamily(PortableFontFamily)
                    .FontSize((float)run.Style.FontSizePt)
                    .FontColor(ToQuestColor(run.Style.ForegroundHex));
                continue;
            }

            var span = text.Span(run.Text)
                .FontFamily(PortableFontFamily)
                .FontSize((float)run.Style.FontSizePt)
                .FontColor(ToQuestColor(run.Style.ForegroundHex));
            if (run.Style.Bold) span.Bold();
            if (run.Style.Italic) span.Italic();
            if (run.Style.Underline) span.Underline();
            if (run.Style.Strikethrough) span.Strikethrough();
        }
    }

    private static IEnumerable<DocumentBlock> TraverseBlocks(DocumentBlock block)
    {
        yield return block;
        if (block is DefinitionBlock definition)
        {
            foreach (var child in definition.Blocks.SelectMany(TraverseBlocks))
            {
                yield return child;
            }
        }
    }

    private static void EnsurePortableFonts()
    {
        lock (FontRegistrationLock)
        {
            if (_fontsRegistered)
            {
                return;
            }

            var assembly = typeof(PdfExporter).Assembly;
            foreach (var resourceName in new[]
                     {
                         "MERD.Fonts.Lato.Regular",
                         "MERD.Fonts.Lato.Bold",
                         "MERD.Fonts.Lato.Italic",
                         "MERD.Fonts.Lato.BoldItalic"
                     })
            {
                using var stream = assembly.GetManifestResourceStream(resourceName)
                    ?? throw new InvalidOperationException($"Embedded PDF font '{resourceName}' is unavailable.");
                FontManager.RegisterFont(stream);
            }

            QuestPDF.Settings.UseEnvironmentFonts = false;
            _fontsRegistered = true;
        }
    }

    private static string ToQuestColor(string color)
    {
        var value = color.Trim();
        return value.Length == 9 && value[0] == '#' ? "#" + value[3..] : Colors.Black;
    }
}
