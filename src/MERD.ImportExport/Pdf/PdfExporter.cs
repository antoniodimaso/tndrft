using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MERD.ImportExport.Pdf;

public sealed class PdfExporter : IDocumentExporter
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".pdf"];

    public Task ExportAsync(MerdProject project, string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        QuestPDF.Settings.License = LicenseType.Community;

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
                .FontFamily(project.Document.Settings.DefaultFontFamily)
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
                item.Text(text =>
                {
                    foreach (var run in paragraph.Runs)
                    {
                        if (run.PluginContent is { } pluginInline)
                        {
                            text.Span(pluginInline.Fallback?.PlainText ?? $"[{pluginInline.PluginId}:{pluginInline.TypeId}]")
                                .FontColor(Colors.Grey.Darken1);
                            continue;
                        }

                        if (run.IsMath)
                        {
                            text.Span($"${run.MathLatex}$")
                                .FontFamily("Cascadia Mono")
                                .FontSize((float)run.Style.FontSizePt)
                                .FontColor(ToQuestColor(run.Style.ForegroundHex));
                            continue;
                        }

                        var span = text.Span(run.Text)
                            .FontFamily(run.Style.FontFamily)
                            .FontSize((float)run.Style.FontSizePt)
                            .FontColor(ToQuestColor(run.Style.ForegroundHex));
                        if (run.Style.Bold) span.Bold();
                        if (run.Style.Italic) span.Italic();
                        if (run.Style.Underline) span.Underline();
                        if (run.Style.Strikethrough) span.Strikethrough();
                    }
                });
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
                            row.RelativeItem().Text(text =>
                            {
                                foreach (var run in list.Items[itemIndex].Runs)
                                {
                                    if (run.PluginContent is { } pluginInline)
                                    {
                                        text.Span(pluginInline.Fallback?.PlainText ?? $"[{pluginInline.PluginId}:{pluginInline.TypeId}]")
                                            .FontColor(Colors.Grey.Darken1);
                                        continue;
                                    }

                                    if (run.IsMath)
                                    {
                                        text.Span($"${run.MathLatex}$")
                                            .FontFamily("Cascadia Mono")
                                            .FontSize((float)run.Style.FontSizePt)
                                            .FontColor(ToQuestColor(run.Style.ForegroundHex));
                                        continue;
                                    }

                                    var span = text.Span(run.Text)
                                        .FontFamily(run.Style.FontFamily)
                                        .FontSize((float)run.Style.FontSizePt)
                                        .FontColor(ToQuestColor(run.Style.ForegroundHex));
                                    if (run.Style.Bold) span.Bold();
                                    if (run.Style.Italic) span.Italic();
                                }
                            });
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
                    .Image(asset.Data)
                    .FitArea();
                if (!string.IsNullOrWhiteSpace(image.Caption))
                {
                    column.Item().AlignCenter().Text(image.Caption).FontSize(9).Italic().FontColor(Colors.Grey.Darken1);
                }
                break;

            case MathBlock math:
                // PDF export remains fully local and platform-neutral. The original LaTeX
                // is preserved even when a TeX renderer is unavailable in the export layer.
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
                    .FontFamily("Cascadia Mono")
                    .FontSize(11);
                break;

            case DrawingBlock drawing:
                column.Item()
                    .AlignCenter()
                    .Width((float)drawing.WidthMm, Unit.Millimetre)
                    .Height((float)drawing.HeightMm, Unit.Millimetre)
                    .Svg(SvgDrawingRenderer.Render(drawing));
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

            case PluginBlock plugin:
                if (plugin.Fallback?.PreviewAssetId is Guid previewId
                    && project.FindAsset(previewId) is { } previewAsset
                    && previewAsset.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    column.Item().AlignCenter().Image(previewAsset.Data).FitWidth();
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

    private static string ToQuestColor(string color)
    {
        var value = color.Trim();
        return value.Length == 9 && value[0] == '#' ? "#" + value[3..] : Colors.Black;
    }
}
