using System.Collections.Immutable;
using MERD.Kernel;

namespace MERD.ImportExport.Contracts;

public static class MerdExchangeSchema
{
    public const int CurrentVersion = 1;
}

public sealed record MerdExchangeDocument(
    int SchemaVersion,
    string Title,
    ImmutableArray<MerdExchangeNode> Nodes,
    ImmutableArray<MerdExchangePluginState> PluginStates = default,
    ImmutableArray<MerdExchangeAsset> Assets = default,
    ImmutableDictionary<string, string>? Metadata = null)
{
    public static MerdExchangeDocument Create(string title, IEnumerable<MerdExchangeNode> nodes)
        => new(MerdExchangeSchema.CurrentVersion, title, nodes.ToImmutableArray());
}

public sealed record MerdExchangeNode(
    Guid Id,
    string Title,
    MerdExchangeNodeKind Kind,
    MerdExchangePage? Page = null,
    ImmutableArray<MerdExchangeNode> Children = default);

public enum MerdExchangeNodeKind { Section, Page }

public sealed record MerdExchangePage(
    ImmutableArray<MerdExchangeBlock> Blocks,
    ImmutableDictionary<string, string>? Metadata = null);

public sealed record MerdExchangeBlock(
    Guid Id,
    MerdExchangeBlockKind Kind,
    MerdExchangeParagraph? Paragraph = null,
    MerdExchangePluginContent? PluginContent = null,
    ImmutableDictionary<string, string>? Metadata = null,
    MerdExchangeList? List = null);

public enum MerdExchangeBlockKind { Paragraph, List, HorizontalRule, Plugin, Fallback }

public sealed record MerdExchangeParagraph(
    string Role,
    MerdExchangeTextStyle Style,
    ImmutableArray<MerdExchangeInlineRun> Runs);

public sealed record MerdExchangeList(
    bool Ordered,
    int StartIndex,
    ImmutableArray<MerdExchangeListItem> Items);

public sealed record MerdExchangeListItem(
    Guid Id,
    MerdExchangeTextStyle Style,
    ImmutableArray<MerdExchangeInlineRun> Runs);

public sealed record MerdExchangeInlineRun(
    Guid Id,
    string Text,
    MerdExchangeTextStyle Style,
    MerdExchangePluginContent? PluginContent = null,
    ImmutableArray<MerdExchangeInlineMark> Marks = default);

public sealed record MerdExchangeInlineMark(
    Guid Id,
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload);

public sealed record MerdExchangeTextStyle(
    string? FontFamily = null,
    double? FontSizePt = null,
    string? Foreground = null,
    bool Bold = false,
    bool Italic = false,
    bool Underline = false,
    bool Strike = false,
    string? Background = null,
    string? VerticalAlignment = null);

public sealed record MerdExchangePluginContent(
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    ImmutableArray<Guid> AssetIds = default,
    MerdExchangeFallback? Fallback = null,
    PluginPayload? ExtensionData = null);

public sealed record MerdExchangeFallback(
    string Label,
    string? PlainText = null,
    Guid? PreviewAssetId = null,
    PluginPayload? ExtensionData = null);

public sealed record MerdExchangePluginState(
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    ImmutableArray<Guid> AssetIds = default,
    PluginPayload? ExtensionData = null);

public sealed record MerdExchangeAsset(
    Guid Id,
    string FileName,
    string MediaType,
    long Length,
    string Sha256,
    Stream? Content = null);

public sealed record MerdFormatFileMetadata(
    string FileName,
    string Extension,
    string? MediaType,
    long? Length,
    ImmutableDictionary<string, string>? Properties = null);

public sealed record MerdFormatImportContext(
    MerdFormatFileMetadata File,
    IMerdFormatAssetSink Assets,
    MerdFormatLimits Limits,
    CancellationToken CancellationToken);

public sealed record MerdFormatExportContext(
    MerdFormatFileMetadata File,
    IMerdFormatAssetSource Assets,
    MerdFormatLimits Limits,
    CancellationToken CancellationToken);

public sealed record MerdFormatLimits(
    long MaximumInputBytes = 512L * 1024L * 1024L,
    int MaximumNodes = 100_000,
    int MaximumBlocks = 1_000_000,
    int MaximumPluginPayloadBytes = 4 * 1024 * 1024);

public interface IMerdFormatImporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    ValueTask<MerdExchangeDocument> ImportAsync(
        Stream input,
        MerdFormatImportContext context,
        CancellationToken cancellationToken = default);
}

public interface IMerdFormatExporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    ValueTask ExportAsync(
        MerdExchangeDocument document,
        Stream output,
        MerdFormatExportContext context,
        CancellationToken cancellationToken = default);
}

public interface IMerdFormatAssetSink
{
    ValueTask<MerdExchangeAsset> AddAsync(
        string fileName,
        string mediaType,
        Stream content,
        CancellationToken cancellationToken = default);
}

public interface IMerdFormatAssetSource
{
    MerdExchangeAsset? Find(Guid assetId);
    ValueTask<Stream?> OpenReadAsync(Guid assetId, CancellationToken cancellationToken = default);
}

public sealed record MerdMarkdownProjection(
    string PluginId,
    string TypeId,
    Func<MerdExchangePluginContent, string?>? RenderBlock = null,
    Func<MerdExchangePluginContent, string?>? RenderInline = null,
    Func<string, MerdExchangePluginContent?>? ParseBlock = null,
    Func<string, MerdExchangePluginContent?>? ParseInline = null,
    Func<MerdExchangeInlineMark, string, string?>? RenderMark = null);

public enum MerdPdfFragmentKind { Text, Image, Box }

public sealed record MerdPdfRenderFragment(
    MerdPdfFragmentKind Kind,
    string? Text = null,
    Guid? AssetId = null,
    bool Emphasized = false,
    string? Foreground = null,
    bool Underlined = false,
    string? LinkUri = null);

public sealed record MerdPdfProjection(
    string PluginId,
    string TypeId,
    Func<MerdExchangePluginContent, MerdPdfRenderFragment?>? RenderBlock = null,
    Func<MerdExchangePluginContent, MerdPdfRenderFragment?>? RenderInline = null,
    Func<MerdExchangeInlineMark, string, MerdPdfRenderFragment?>? RenderMark = null);
