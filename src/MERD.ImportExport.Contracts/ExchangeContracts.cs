using System.Collections.Immutable;
using MERD.Kernel;

namespace MERD.ImportExport.Contracts;

public static class ExchangeSchema
{
    public const int CurrentVersion = 1;
}

public sealed record ExchangeDocument(
    int SchemaVersion,
    string Title,
    ImmutableArray<ExchangeNode> Nodes,
    ImmutableArray<ExchangePluginState> PluginStates = default,
    ImmutableArray<ExchangeAsset> Assets = default,
    ImmutableDictionary<string, string>? Metadata = null)
{
    public static ExchangeDocument Create(string title, IEnumerable<ExchangeNode> nodes)
        => new(ExchangeSchema.CurrentVersion, title, nodes.ToImmutableArray());
}

public sealed record ExchangeNode(
    Guid Id,
    string Title,
    ExchangeNodeKind Kind,
    ExchangePage? Page = null,
    ImmutableArray<ExchangeNode> Children = default);

public enum ExchangeNodeKind { Section, Page }

public sealed record ExchangePage(
    ImmutableArray<ExchangeBlock> Blocks,
    ImmutableDictionary<string, string>? Metadata = null);

public sealed record ExchangeBlock(
    Guid Id,
    ExchangeBlockKind Kind,
    ExchangeParagraph? Paragraph = null,
    ExchangePluginContent? PluginContent = null,
    ImmutableDictionary<string, string>? Metadata = null,
    ExchangeList? List = null);

public enum ExchangeBlockKind { Paragraph, List, HorizontalRule, Plugin, Fallback }

public sealed record ExchangeParagraph(
    string Role,
    ExchangeTextStyle Style,
    ImmutableArray<ExchangeInlineRun> Runs);

public sealed record ExchangeList(
    bool Ordered,
    int StartIndex,
    ImmutableArray<ExchangeListItem> Items);

public sealed record ExchangeListItem(
    Guid Id,
    ExchangeTextStyle Style,
    ImmutableArray<ExchangeInlineRun> Runs);

public sealed record ExchangeInlineRun(
    Guid Id,
    string Text,
    ExchangeTextStyle Style,
    ExchangePluginContent? PluginContent = null,
    ImmutableArray<ExchangeInlineMark> Marks = default);

public sealed record ExchangeInlineMark(
    Guid Id,
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload);

public sealed record ExchangeTextStyle(
    string? FontFamily = null,
    double? FontSizePt = null,
    string? Foreground = null,
    bool Bold = false,
    bool Italic = false,
    bool Underline = false,
    bool Strike = false,
    string? Background = null,
    string? VerticalAlignment = null);

public sealed record ExchangePluginContent(
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    ImmutableArray<Guid> AssetIds = default,
    ExchangePluginRecoveryRepresentation? Fallback = null,
    PluginPayload? ExtensionData = null);

public sealed record ExchangePluginRecoveryRepresentation(
    string Label,
    string? PlainText = null,
    Guid? PreviewAssetId = null,
    PluginPayload? ExtensionData = null);

public sealed record ExchangePluginState(
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    ImmutableArray<Guid> AssetIds = default,
    PluginPayload? ExtensionData = null);

public sealed record ExchangeAsset(
    Guid Id,
    string FileName,
    string MediaType,
    long Length,
    string Sha256,
    Stream? Content = null);

public sealed record DocumentFormatFileMetadata(
    string FileName,
    string Extension,
    string? MediaType,
    long? Length,
    ImmutableDictionary<string, string>? Properties = null);

public sealed record DocumentFormatImportContext(
    DocumentFormatFileMetadata File,
    IDocumentFormatAssetSink Assets,
    DocumentFormatLimits Limits,
    CancellationToken CancellationToken);

public sealed record DocumentFormatExportContext(
    DocumentFormatFileMetadata File,
    IDocumentFormatAssetSource Assets,
    DocumentFormatLimits Limits,
    CancellationToken CancellationToken);

public sealed record DocumentFormatLimits(
    long MaximumInputBytes = 512L * 1024L * 1024L,
    int MaximumNodes = 100_000,
    int MaximumBlocks = 1_000_000,
    int MaximumPluginPayloadBytes = 4 * 1024 * 1024);

public interface IDocumentFormatImporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    ValueTask<ExchangeDocument> ImportAsync(
        Stream input,
        DocumentFormatImportContext context,
        CancellationToken cancellationToken = default);
}

public interface IDocumentFormatExporter
{
    IReadOnlyCollection<string> SupportedExtensions { get; }
    ValueTask ExportAsync(
        ExchangeDocument document,
        Stream output,
        DocumentFormatExportContext context,
        CancellationToken cancellationToken = default);
}

public interface IDocumentFormatAssetSink
{
    ValueTask<ExchangeAsset> AddAsync(
        string fileName,
        string mediaType,
        Stream content,
        CancellationToken cancellationToken = default);
}

public interface IDocumentFormatAssetSource
{
    ValueTask<ExchangeAsset?> FindAsync(Guid assetId, CancellationToken cancellationToken = default);
    ValueTask<Stream?> OpenReadAsync(Guid assetId, CancellationToken cancellationToken = default);
}

public sealed record MarkdownProjection(
    string PluginId,
    string TypeId,
    Func<ExchangePluginContent, string?>? RenderBlock = null,
    Func<ExchangePluginContent, string?>? RenderInline = null,
    Func<string, ExchangePluginContent?>? ParseBlock = null,
    Func<string, ExchangePluginContent?>? ParseInline = null,
    Func<ExchangeInlineMark, string, string?>? RenderMark = null);

public enum PdfFragmentKind { Text, Image, Box }

public sealed record PdfRenderFragment(
    PdfFragmentKind Kind,
    string? Text = null,
    Guid? AssetId = null,
    bool Emphasized = false,
    string? Foreground = null,
    bool Underlined = false,
    string? LinkUri = null);

public sealed record PdfProjection(
    string PluginId,
    string TypeId,
    Func<ExchangePluginContent, PdfRenderFragment?>? RenderBlock = null,
    Func<ExchangePluginContent, PdfRenderFragment?>? RenderInline = null,
    Func<ExchangeInlineMark, string, PdfRenderFragment?>? RenderMark = null);
