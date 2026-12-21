using System.Collections.Immutable;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.ImportExport.Contracts;
using tndrft.Plugin.SDK;

namespace tndrft.Extensibility.Registry;

internal sealed class SdkDocumentImporterAdapter(
    IDocumentFormatImporter importer,
    PluginContext pluginContext) : IDocumentImporter
{
    public IReadOnlyCollection<string> SupportedExtensions => importer.SupportedExtensions;

    public async Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var metadata = new DocumentFormatFileMetadata(
            Path.GetFileName(path), Path.GetExtension(path), null, input.Length);
        var exchange = await importer.ImportAsync(
            input,
            new DocumentFormatImportContext(metadata, new PluginAssetSink(pluginContext), new(), cancellationToken),
            cancellationToken).ConfigureAwait(false);
        ExchangeDocumentValidator.EnsureValid(exchange);
        return ExchangeProjectConverter.ToDomain(exchange);
    }
}

internal sealed class SdkDocumentExporterAdapter(
    IDocumentFormatExporter exporter,
    PluginContext pluginContext) : IDocumentExporter
{
    public IReadOnlyCollection<string> SupportedExtensions => exporter.SupportedExtensions;

    public async Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
    {
        var exchange = ExchangeProjectConverter.FromDomain(project);
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var metadata = new DocumentFormatFileMetadata(Path.GetFileName(path), Path.GetExtension(path), null, null);
        await exporter.ExportAsync(
            exchange, output,
            new DocumentFormatExportContext(metadata, new PluginAssetSource(pluginContext), new(), cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class PluginAssetSink(PluginContext context) : IDocumentFormatAssetSink
{
    public async ValueTask<ExchangeAsset> AddAsync(
        string fileName, string mediaType, Stream content, CancellationToken cancellationToken = default)
    {
        var temporary = Path.Combine(Path.GetTempPath(), $"tndrft-plugin-asset-{Guid.NewGuid():N}");
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                               64 * 1024, FileOptions.Asynchronous))
            {
                await content.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }
            var result = await context.Assets.ImportAsync(new PluginAssetImportRequest(temporary), cancellationToken)
                .ConfigureAwait(false);
            if (!result.Succeeded)
                throw new InvalidDataException(result.Error ?? "The plugin asset could not be imported.");
            var info = await context.Assets.FindAsync(result.Value, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The imported plugin asset could not be inspected.");
            return new ExchangeAsset(info.Id, info.FileName, info.MediaType, info.Length, info.Sha256);
        }
        finally
        {
            DeleteTemporaryAsset(temporary);
        }
    }

    private static void DeleteTemporaryAsset(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"The temporary plug-in asset '{path}' could not be removed.", exception);
        }
    }
}

internal sealed class PluginAssetSource(PluginContext context) : IDocumentFormatAssetSource
{
    public async ValueTask<ExchangeAsset?> FindAsync(
        Guid assetId,
        CancellationToken cancellationToken = default)
    {
        var asset = await context.Assets.FindAsync(assetId, cancellationToken).ConfigureAwait(false);
        return asset is null ? null : new(asset.Id, asset.FileName, asset.MediaType, asset.Length, asset.Sha256);
    }

    public ValueTask<Stream?> OpenReadAsync(Guid assetId, CancellationToken cancellationToken = default)
        => context.Assets.OpenReadAsync(assetId, cancellationToken);
}

internal static class ExchangeProjectConverter
{
    public static DocumentProject ToDomain(ExchangeDocument exchange)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        var nodes = (exchange.Nodes.IsDefault ? [] : exchange.Nodes).Select(ToDomainNode).ToArray();
        if (nodes.Length == 0) nodes = [DocumentNode.PageNode("Page 1")];
        var document = ProjectDocument.Rehydrate(
            Guid.NewGuid(), exchange.Title, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            DocumentSettings.Create(), (exchange.PluginStates.IsDefault ? [] : exchange.PluginStates).Select(ToDomainState), [], null, nodes: nodes);
        return DocumentProject.Rehydrate(document);
    }

    public static ExchangeDocument FromDomain(DocumentProject project)
        => new(
            ExchangeSchema.CurrentVersion,
            project.Document.Title,
            project.Document.Nodes.Select(FromDomainNode).ToImmutableArray(),
            project.Document.PluginStates.Select(state => new ExchangePluginState(
                state.PluginId, state.TypeId, state.SchemaVersion, state.Data, state.AssetIds, state.ExtensionData)).ToImmutableArray(),
            project.Assets.Values.Select(asset => new ExchangeAsset(
                asset.Id, asset.FileName, asset.MediaType, asset.Length, asset.Sha256)).ToImmutableArray());

    private static DocumentNode ToDomainNode(ExchangeNode node)
        => node.Kind == ExchangeNodeKind.Page
            ? DocumentNode.Rehydrate(node.Id == Guid.Empty ? Guid.NewGuid() : node.Id,
                DocumentNodeKind.Page, string.IsNullOrWhiteSpace(node.Title) ? "Page" : node.Title,
                page: PageContent.Rehydrate(Guid.NewGuid(), PageSettings.Create(),
                    (node.Page?.Blocks.IsDefault == false ? node.Page.Blocks.Select(ToDomainBlock) : [ParagraphBlock.FromText(string.Empty)]))
            )
            : DocumentNode.Rehydrate(node.Id == Guid.Empty ? Guid.NewGuid() : node.Id,
                DocumentNodeKind.Chapter, string.IsNullOrWhiteSpace(node.Title) ? "Section" : node.Title,
                (node.Children.IsDefault ? [] : node.Children).Select(ToDomainNode));

    private static DocumentBlock ToDomainBlock(ExchangeBlock block)
    {
        if (block.PluginContent is { } plugin)
            return PluginBlock.Create(block.Id == Guid.Empty ? Guid.NewGuid() : block.Id,
                plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Payload,
                plugin.AssetIds.IsDefault ? [] : plugin.AssetIds, ToDomainRecovery(plugin.Fallback), plugin.ExtensionData);
        if (block.Kind == ExchangeBlockKind.HorizontalRule)
            return HorizontalRuleBlock.Create();
        if (block.Kind == ExchangeBlockKind.List && block.List is { } list)
            return ListBlock.Create(
                block.Id == Guid.Empty ? Guid.NewGuid() : block.Id,
                list.Ordered,
                Math.Max(1, list.StartIndex),
                (list.Items.IsDefault ? [] : list.Items).Select(item => ListItemContent.Create(
                    item.Id == Guid.Empty ? Guid.NewGuid() : item.Id,
                    ParagraphStyle.Default,
                    (item.Runs.IsDefault ? [] : item.Runs).Select(ToDomainRun))));
        var paragraph = block.Paragraph ?? new ExchangeParagraph(
            "Normal", new ExchangeTextStyle(), [new ExchangeInlineRun(Guid.NewGuid(), "", new())]);
        return ParagraphBlock.Create(
            block.Id == Guid.Empty ? Guid.NewGuid() : block.Id,
            ParseRole(paragraph.Role), ParagraphStyle.Default,
            (paragraph.Runs.IsDefault ? [] : paragraph.Runs).Select(ToDomainRun));
    }

    private static InlineRun ToDomainRun(ExchangeInlineRun run)
    {
        var style = run.Style;
        return InlineRun.Create(
            run.Id == Guid.Empty ? Guid.NewGuid() : run.Id,
            run.Text,
            TextStyle.Create(style.FontFamily ?? TextStyle.DefaultFontFamily,
                style.FontSizePt ?? TextStyle.DefaultFontSizePt,
                style.Foreground ?? "#FF000000", style.Background,
                style.Bold, style.Italic, style.Underline, style.Strike),
            run.PluginContent is { } plugin
                ? PluginInlineContent.Create(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion,
                    plugin.Payload, plugin.AssetIds, ToDomainRecovery(plugin.Fallback), plugin.ExtensionData)
                : null,
            (run.Marks.IsDefault ? [] : run.Marks).Select(mark => tndrft.Kernel.PluginInlineMark.Create(
                mark.Id == Guid.Empty ? Guid.NewGuid() : mark.Id,
                mark.PluginId,
                mark.TypeId,
                mark.SchemaVersion,
                mark.Payload)));
    }

    private static ExchangeNode FromDomainNode(DocumentNode node)
        => new(
            node.Id, node.Title,
            node.IsPage ? ExchangeNodeKind.Page : ExchangeNodeKind.Section,
            node.IsPage
                ? new ExchangePage(node.Page!.Blocks.Select(FromDomainBlock).ToImmutableArray())
                : null,
            node.Children.Select(FromDomainNode).ToImmutableArray());

    private static ExchangeBlock FromDomainBlock(DocumentBlock block)
        => block switch
        {
            PluginBlock plugin => new(block.Id, ExchangeBlockKind.Plugin,
                PluginContent: new(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data,
                    plugin.AssetIds, FromDomainRecovery(plugin.RecoveryRepresentation), plugin.ExtensionData)),
            ParagraphBlock paragraph => new(block.Id, ExchangeBlockKind.Paragraph,
                Paragraph: new(paragraph.Role.ToString(), new(), paragraph.Runs.Select(FromDomainRun).ToImmutableArray())),
            ListBlock list => new(block.Id, ExchangeBlockKind.List,
                List: new(list.Ordered, list.StartIndex, list.Items.Select(item => new ExchangeListItem(
                    item.Id, new(), item.Runs.Select(FromDomainRun).ToImmutableArray())).ToImmutableArray())),
            HorizontalRuleBlock => new(block.Id, ExchangeBlockKind.HorizontalRule),
            _ => new(block.Id, ExchangeBlockKind.Fallback,
                Paragraph: new("Normal", new(), [new(Guid.NewGuid(), "", new())]))
        };

    private static ExchangeInlineRun FromDomainRun(InlineRun run)
        => new(run.Id, run.Text, new(run.Style.FontFamily, run.Style.FontSizePt, run.Style.ForegroundHex,
            run.Style.Bold, run.Style.Italic, run.Style.Underline, run.Style.Strikethrough,
            run.Style.HighlightHex), run.PluginContent is { } plugin
            ? new(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data,
                plugin.AssetIds, FromDomainRecovery(plugin.RecoveryRepresentation), plugin.ExtensionData)
            : null,
            run.Marks.Select(mark => new ExchangeInlineMark(
                mark.Id, mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload)).ToImmutableArray());

    private static PluginDocumentState ToDomainState(ExchangePluginState state)
        => PluginDocumentState.Create(state.PluginId, state.TypeId, state.SchemaVersion, state.Payload, state.AssetIds, state.ExtensionData);

    private static tndrft.Domain.Blocks.PluginRecoveryRepresentation? ToDomainRecovery(
        ExchangePluginRecoveryRepresentation? recovery)
        => recovery is null ? null : tndrft.Domain.Blocks.PluginRecoveryRepresentation.Create(
            recovery.Label, recovery.PlainText, recovery.PreviewAssetId, recovery.ExtensionData);

    private static ExchangePluginRecoveryRepresentation? FromDomainRecovery(
        tndrft.Domain.Blocks.PluginRecoveryRepresentation? recovery)
        => recovery is null ? null : new(recovery.Label, recovery.PlainText, recovery.PreviewAssetId, recovery.ExtensionData);

    private static ParagraphRole ParseRole(string role)
        => Enum.TryParse<ParagraphRole>(role, true, out var value) ? value : ParagraphRole.Normal;
}
