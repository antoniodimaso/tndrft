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
    private readonly Dictionary<(string PluginId, string TypeId), PdfProjection> _projections;

    public PdfExporter(IEnumerable<PdfProjection>? projections = null)
        => _projections = (projections ?? [])
            .GroupBy(item => (item.PluginId, item.TypeId))
            .ToDictionary(group => group.Key, group => group.First());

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

    public async Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        QuestPDF.Settings.License = LicenseType.Community;
        EnsurePortableFonts();
        var materializedAssets = await MaterializeAssetsAsync(project, cancellationToken).ConfigureAwait(false);

        var pages = project.Document.Traverse()
            .Where(node => node.IsPage && node.Page is not null)
            .ToArray();

        var document = Document.Create(container =>
        {
            foreach (var node in pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ComposePage(container, node, project, _projections, materializedAssets);
            }
        });

        document.GeneratePdf(path);
    }

    private static void ComposePage(
        IDocumentContainer container,
        DocumentNode node,
        DocumentProject project,
        IReadOnlyDictionary<(string PluginId, string TypeId), PdfProjection> projections,
        IReadOnlyDictionary<Guid, byte[]> materializedAssets)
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
                    ComposeBlock(column, block, project, projections, materializedAssets);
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
        DocumentProject project,
        IReadOnlyDictionary<(string PluginId, string TypeId), PdfProjection> projections,
        IReadOnlyDictionary<Guid, byte[]> materializedAssets)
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
                projections.TryGetValue((plugin.PluginId, plugin.TypeId), out var projection);
                var fragment = projection?.RenderBlock?.Invoke(ToExchange(plugin));
                if (fragment is not null)
                {
                    ComposeFragment(column, fragment, project, materializedAssets);
                    break;
                }
                if (plugin.RecoveryRepresentation?.PreviewAssetId is Guid previewId
                    && project.FindAsset(previewId) is { } previewAsset
                    && previewAsset.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    column.Item().AlignCenter().Image(materializedAssets[previewAsset.Id]).FitWidth();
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
                            content.Item().Text(plugin.RecoveryRepresentation?.Label ?? $"{plugin.PluginId}:{plugin.TypeId}").Bold();
                            content.Item().Text(plugin.RecoveryRepresentation?.PlainText ?? "Plug-in content unavailable.").FontColor(Colors.Grey.Darken1);
                        });
                }
                break;
        }
    }

    private static void ComposeRuns(
        TextDescriptor text,
        IEnumerable<InlineRun> runs,
        IReadOnlyDictionary<(string PluginId, string TypeId), PdfProjection> projections)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is { } pluginInline)
            {
                projections.TryGetValue((pluginInline.PluginId, pluginInline.TypeId), out var projection);
                var fragment = projection?.RenderInline?.Invoke(ToExchange(pluginInline));
                if (fragment is { Kind: PdfFragmentKind.Text } inlineText)
                {
                    var projected = text.Span(inlineText.Text ?? string.Empty)
                        .FontFamily(PortableFontFamily)
                        .FontSize((float)run.Style.FontSizePt)
                        .FontColor(ToQuestColor(inlineText.Foreground ?? "#FF000000"));
                    if (inlineText.Emphasized) projected.Bold();
                    continue;
                }
                text.Span(pluginInline.RecoveryRepresentation?.PlainText ?? $"[{pluginInline.PluginId}:{pluginInline.TypeId}]")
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

    private static PdfRenderFragment? RenderMark(
        InlineRun run,
        IReadOnlyDictionary<(string PluginId, string TypeId), PdfProjection> projections)
    {
        if (run.Marks.IsDefaultOrEmpty) return null;
        PdfRenderFragment? rendered = null;
        foreach (var mark in run.Marks)
        {
            projections.TryGetValue((mark.PluginId, mark.TypeId), out var projection);
            var exchange = new ExchangeInlineMark(
                mark.Id, mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload);
            rendered = projection?.RenderMark?.Invoke(exchange, rendered?.Text ?? run.Text) ?? rendered;
        }
        return rendered;
    }

    private static IEnumerable<DocumentBlock> TraverseBlocks(DocumentBlock block)
    {
        yield return block;
    }

    private static void ComposeFragment(
        ColumnDescriptor column,
        PdfRenderFragment fragment,
        DocumentProject project,
        IReadOnlyDictionary<Guid, byte[]> materializedAssets)
    {
        switch (fragment.Kind)
        {
            case PdfFragmentKind.Image when fragment.AssetId is Guid assetId
                && project.FindAsset(assetId) is { } asset:
                column.Item().AlignCenter().Image(materializedAssets[asset.Id]).FitArea();
                break;
            case PdfFragmentKind.Box:
                column.Item().Border(1).Background(Colors.Grey.Lighten4).Padding(8)
                    .Text(fragment.Text ?? string.Empty);
                break;
            default:
                column.Item().Text(fragment.Text ?? string.Empty).FontFamily(PortableFontFamily);
                break;
        }
    }

    private static ExchangePluginContent ToExchange(PluginBlock plugin)
        => new(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds,
            plugin.RecoveryRepresentation is null ? null : new ExchangePluginRecoveryRepresentation(
                plugin.RecoveryRepresentation.Label, plugin.RecoveryRepresentation.PlainText, plugin.RecoveryRepresentation.PreviewAssetId),
            plugin.ExtensionData);

    private static ExchangePluginContent ToExchange(PluginInlineContent plugin)
        => new(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds,
            plugin.RecoveryRepresentation is null ? null : new ExchangePluginRecoveryRepresentation(
                plugin.RecoveryRepresentation.Label, plugin.RecoveryRepresentation.PlainText, plugin.RecoveryRepresentation.PreviewAssetId),
            plugin.ExtensionData);

    private static async Task<IReadOnlyDictionary<Guid, byte[]>> MaterializeAssetsAsync(
        DocumentProject project,
        CancellationToken cancellationToken)
    {
        var assets = new Dictionary<Guid, byte[]>();
        foreach (var asset in project.Assets.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            assets.Add(asset.Id, await MaterializeAsync(asset, cancellationToken).ConfigureAwait(false));
        }
        return assets;
    }

    private static async Task<byte[]> MaterializeAsync(
        MERD.Domain.Assets.ProjectAsset asset,
        CancellationToken cancellationToken)
    {
        if (asset.Length > MERD.Domain.Validation.DomainRules.MaxAssetBytes)
            throw new InvalidDataException("The PDF image exceeds the asset limit.");
        if (asset.Content.TryGetMemory() is { } memory) return memory.ToArray();
        await using var stream = await asset.Content.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)asset.Length));
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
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
