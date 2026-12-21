using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;

namespace tndrft.Infrastructure.Storage;

internal sealed class PersistenceProject
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ModifiedUtc { get; set; }
    public PersistenceDocumentSettings Settings { get; set; } = new();
    public List<PersistencePluginState> PluginStates { get; set; } = [];
    public List<PersistenceQuarantine> PluginQuarantine { get; set; } = [];
    public Guid? LastActivePageNodeId { get; set; }
    public List<PersistenceNode> Nodes { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceNode
{
    public Guid Id { get; set; }
    public DocumentNodeKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public List<PersistenceNode> Children { get; set; } = [];
    public PersistencePage? Page { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistencePage
{
    public Guid Id { get; set; }
    public PersistencePageSettings Settings { get; set; } = new();
    public List<PersistenceBlock> Blocks { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(PersistenceParagraph), "paragraph")]
[JsonDerivedType(typeof(PersistenceList), "list")]
[JsonDerivedType(typeof(PersistenceRule), "horizontal-rule")]
[JsonDerivedType(typeof(PersistencePluginBlock), "plugin")]
internal abstract class PersistenceBlock
{
    public Guid Id { get; set; }
}

internal sealed class PersistenceParagraph : PersistenceBlock
{
    public ParagraphRole Role { get; set; }
    public PersistenceParagraphStyle Style { get; set; } = new();
    public List<PersistenceRun> Runs { get; set; } = [];
}

internal sealed class PersistenceList : PersistenceBlock
{
    public bool Ordered { get; set; }
    public int StartIndex { get; set; } = 1;
    public List<PersistenceListItem> Items { get; set; } = [];
}

internal sealed class PersistenceListItem
{
    public Guid Id { get; set; }
    public List<PersistenceRun> Runs { get; set; } = [];
    public PersistenceParagraphStyle Style { get; set; } = new();
}

internal sealed class PersistenceRule : PersistenceBlock
{
    public double ThicknessPt { get; set; } = 1;
    public string ColorHex { get; set; } = "#FF808080";
}

internal sealed class PersistencePluginBlock : PersistenceBlock
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    public PersistenceFallback? Fallback { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceRun
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public PersistencePluginInline? PluginContent { get; set; }
    public PersistenceTextStyle Style { get; set; } = new();
    public List<PersistenceInlineMark> Marks { get; set; } = [];
}

internal sealed class PersistenceInlineMark
{
    public Guid Id { get; set; }
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
}

internal sealed class PersistencePluginInline
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    public PersistenceFallback? Fallback { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceFallback
{
    public string Label { get; set; } = "Plug-in content";
    public string? PlainText { get; set; }
    public Guid? PreviewAssetId { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistencePluginState
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceQuarantine
{
    public Guid Id { get; set; }
    public PluginQuarantineScope Scope { get; set; }
    public Guid? ContentId { get; set; }
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; }
    public string Reason { get; set; } = string.Empty;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    public PersistenceFallback? Fallback { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceDocumentSettings
{
    public string DefaultFontFamily { get; set; } = TextStyle.DefaultFontFamily;
    public double DefaultFontSizePt { get; set; } = TextStyle.DefaultFontSizePt;
    public bool SpellCheckEnabled { get; set; } = true;
    public bool CreateBackupOnSave { get; set; } = true;
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistencePageSettings
{
    public double WidthMm { get; set; } = 210;
    public double HeightMm { get; set; } = 297;
    public double MarginTopMm { get; set; } = 20;
    public double MarginRightMm { get; set; } = 20;
    public double MarginBottomMm { get; set; } = 20;
    public double MarginLeftMm { get; set; } = 20;
    public string BackgroundHex { get; set; } = "#FFFFFFFF";
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceTextStyle
{
    public string FontFamily { get; set; } = TextStyle.DefaultFontFamily;
    public double FontSizePt { get; set; } = TextStyle.DefaultFontSizePt;
    public string ForegroundHex { get; set; } = "#FF000000";
    public string? HighlightHex { get; set; }
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Strikethrough { get; set; }
    public bool Code { get; set; }
    public bool Superscript { get; set; }
    public bool Subscript { get; set; }
}

internal sealed class PersistenceParagraphStyle
{
    public ParagraphAlignment Alignment { get; set; }
    public double SpaceBeforePt { get; set; }
    public double SpaceAfterPt { get; set; } = 6;
    public double LineSpacing { get; set; } = 1.15;
    public double FirstLineIndentMm { get; set; }
    public double LeftIndentMm { get; set; }
    public double RightIndentMm { get; set; }
}
