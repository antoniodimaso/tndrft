using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.ImportExport.Contracts;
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
    private readonly IReadOnlyList<MerdPdfProjection> _projections;

    public PdfExporter(IEnumerable<MerdPdfProjection>? projections = null)
        => _projections = (projections ?? []).ToArray();

    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".pdf"];

    public IReadOnlyList<DocumentExportWarning> Analyze(DocumentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var blocks = snapshot.Document.Traverse()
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

        if (blocks.OfType<PluginBlock>().Any() || runs.Any(run => run.PluginContent is not null))
        {
            warnings.Add(new("pdf.plugin-fallback", "Plug-in content is exported using its preview or fallback."));
        }

        if (snapshot.Document.PluginStates.Length > 0)
        {
            warnings.Add(new("pdf.plugin-state", "Plug-in document state is not included."));
        }

        if (!string.Equals(snapshot.Document.Settings.DefaultFontFamily, PortableFontFamily, StringComparison.OrdinalIgnoreCase)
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
                ComposePage(container, node, project, _projections);
            }
        });

        document.GeneratePdf(path);
        return Task.CompletedTask;
    }

    private static void ComposePage(
        IDocumentContainer container,
        DocumentNode node,
        MerdProject project,
        IReadOnlyList<MerdPdfProjection> projections)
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
                    ComposeBlock(column, block, project, projections);
                }
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.Span(node.Title + " · ").FontSize(8).FontColor(Colors.Grey.Darken1);
                text.CurrentPageNumber().FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        });
    }

    private static void ComposeBlock(
        ColumnDescriptor column,
        DocumentBlock block,
        MerdProject project,
        IReadOnlyList<MerdPdfProjection> projections)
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
                item.Text(text => ComposeRuns(text, paragraph.Runs, projections));
                break;

            case ListBlock list:
                column.Item().Column(listColumn =>
                {
                    listColumn.Spacing(2, Unit.Millimetre);
                    for (var index = 0; index < list.Items.Length; index++)
                    {
                        var itemIndex = index;
                        listColumn.Item().Row(row =>
                        {
                            row.ConstantItem(8, Unit.Millimetre)
                                .Text(list.Ordered ? $"{list.StartIndex + itemIndex}." : "•");
                            row.RelativeItem().Text(text => ComposeRuns(text, list.Items[itemIndex].Runs, projections));
                        });
                    }
                });
                break;

            case HorizontalRuleBlock rule:
                column.Item().LineHorizontal((float)rule.ThicknessPt).LineColor(ToQuestColor(rule.ColorHex));
                break;

            case PluginBlock plugin:
                var projection = projections.FirstOrDefault(item =>
                    string.Equals(item.PluginId, plugin.PluginId, StringComparison.Ordinal)
                    && string.Equals(item.TypeId, plugin.TypeId, StringComparison.Ordinal));
                var fragment = projection?.RenderBlock?.Invoke(ToExchange(plugin));
                if (fragment is not null)
                {
                    ComposeFragment(column, fragment, project);
                    break;
                }
                if (plugin.Fallback?.PreviewAssetId is Guid previewId
                    && project.FindAsset(previewId) is { } previewAsset
                    && previewAsset.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    column.Item().AlignCenter().Image(Materialize(previewAsset)).FitWidth();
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

    private static void ComposeRuns(
        TextDescriptor text,
        IEnumerable<InlineRun> runs,
        IReadOnlyList<MerdPdfProjection> projections)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is { } pluginInline)
            {
                var projection = projections.FirstOrDefault(item =>
                    string.Equals(item.PluginId, pluginInline.PluginId, StringComparison.Ordinal)
                    && string.Equals(item.TypeId, pluginInline.TypeId, StringComparison.Ordinal));
                var fragment = projection?.RenderInline?.Invoke(ToExchange(pluginInline));
                if (fragment is { Kind: MerdPdfFragmentKind.Text } inlineText)
                {
                    var projected = text.Span(inlineText.Text ?? string.Empty)
                        .FontFamily(PortableFontFamily)
                        .FontSize((float)run.Style.FontSizePt)
                        .FontColor(ToQuestColor(inlineText.Foreground ?? "#FF000000"));
                    if (inlineText.Emphasized) projected.Bold();
                    continue;
                }
                text.Span(pluginInline.Fallback?.PlainText ?? $"[{pluginInline.PluginId}:{pluginInline.TypeId}]")
                    .FontColor(Colors.Grey.Darken1);
                continue;
            }

            var markFragment = RenderMark(run, projections);
            var renderedText = markFragment?.Text ?? run.Text;
            var span = (markFragment?.LinkUri is { Length: > 0 } linkUri
                    ? text.Hyperlink(linkUri, renderedText)
                    : text.Span(renderedText))
                .FontFamily(PortableFontFamily)
                .FontSize((float)run.Style.FontSizePt)
                .FontColor(ToQuestColor(markFragment?.Foreground ?? run.Style.ForegroundHex));
            if (run.Style.Bold) span.Bold();
            if (run.Style.Italic) span.Italic();
            if (run.Style.Underline || markFragment?.Underlined == true) span.Underline();
            if (run.Style.Strikethrough) span.Strikethrough();
        }
    }

    private static MerdPdfRenderFragment? RenderMark(
        InlineRun run,
        IReadOnlyList<MerdPdfProjection> projections)
    {
        if (run.Marks.IsDefaultOrEmpty) return null;
        MerdPdfRenderFragment? rendered = null;
        foreach (var mark in run.Marks)
        {
            var projection = projections.FirstOrDefault(item =>
                string.Equals(item.PluginId, mark.PluginId, StringComparison.Ordinal)
                && string.Equals(item.TypeId, mark.TypeId, StringComparison.Ordinal));
            var exchange = new MerdExchangeInlineMark(
                mark.Id, mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload);
            rendered = projection?.RenderMark?.Invoke(exchange, rendered?.Text ?? run.Text) ?? rendered;
        }
        return rendered;
    }

    private static IEnumerable<DocumentBlock> TraverseBlocks(DocumentBlock block)
    {
        yield return block;
    }

    private static void ComposeFragment(ColumnDescriptor column, MerdPdfRenderFragment fragment, MerdProject project)
    {
        switch (fragment.Kind)
        {
            case MerdPdfFragmentKind.Image when fragment.AssetId is Guid assetId
                && project.FindAsset(assetId) is { } asset:
                column.Item().AlignCenter().Image(Materialize(asset)).FitArea();
                break;
            case MerdPdfFragmentKind.Box:
                column.Item().Border(1).Background(Colors.Grey.Lighten4).Padding(8)
                    .Text(fragment.Text ?? string.Empty);
                break;
            default:
                column.Item().Text(fragment.Text ?? string.Empty).FontFamily(PortableFontFamily);
                break;
        }
    }

    private static MerdExchangePluginContent ToExchange(PluginBlock plugin)
        => new(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds,
            plugin.Fallback is null ? null : new MerdExchangeFallback(
                plugin.Fallback.Label, plugin.Fallback.PlainText, plugin.Fallback.PreviewAssetId),
            plugin.ExtensionData);

    private static MerdExchangePluginContent ToExchange(PluginInlineContent plugin)
        => new(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds,
            plugin.Fallback is null ? null : new MerdExchangeFallback(
                plugin.Fallback.Label, plugin.Fallback.PlainText, plugin.Fallback.PreviewAssetId),
            plugin.ExtensionData);

    private static byte[] Materialize(MERD.Domain.Assets.ProjectAsset asset)
    {
        if (asset.Length > MERD.Domain.Validation.DomainRules.MaxAssetBytes)
            throw new InvalidDataException("The PDF image exceeds the asset limit.");
        if (asset.Content.TryGetMemory() is { } memory) return memory.ToArray();
        using var stream = asset.Content.OpenReadAsync().AsTask().GetAwaiter().GetResult();
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)asset.Length));
        stream.ReadExactly(bytes);
        return bytes;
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
