using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;

namespace MERD.Infrastructure.Storage;

internal sealed class PersistenceProjectV10
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ModifiedUtc { get; set; }
    public PersistenceDocumentSettingsV10 Settings { get; set; } = new();
    public List<PersistencePluginStateV10> PluginStates { get; set; } = [];
    public List<PersistenceQuarantineV10> PluginQuarantine { get; set; } = [];
    public Guid? LastActivePageNodeId { get; set; }
    public List<PersistenceNodeV10> Nodes { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceNodeV10
{
    public Guid Id { get; set; }
    public DocumentNodeKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public List<PersistenceNodeV10> Children { get; set; } = [];
    public PersistencePageV10? Page { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistencePageV10
{
    public Guid Id { get; set; }
    public PersistencePageSettingsV10 Settings { get; set; } = new();
    public List<PersistenceBlockV10> Blocks { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(PersistenceParagraphV10), "paragraph")]
[JsonDerivedType(typeof(PersistenceListV10), "list")]
[JsonDerivedType(typeof(PersistenceRuleV10), "horizontal-rule")]
[JsonDerivedType(typeof(PersistencePluginBlockV10), "plugin")]
internal abstract class PersistenceBlockV10
{
    public Guid Id { get; set; }
}

internal sealed class PersistenceParagraphV10 : PersistenceBlockV10
{
    public ParagraphRole Role { get; set; }
    public PersistenceParagraphStyleV10 Style { get; set; } = new();
    public List<PersistenceRunV10> Runs { get; set; } = [];
}

internal sealed class PersistenceListV10 : PersistenceBlockV10
{
    public bool Ordered { get; set; }
    public int StartIndex { get; set; } = 1;
    public List<PersistenceListItemV10> Items { get; set; } = [];
}

internal sealed class PersistenceListItemV10
{
    public Guid Id { get; set; }
    public List<PersistenceRunV10> Runs { get; set; } = [];
    public PersistenceParagraphStyleV10 Style { get; set; } = new();
}

internal sealed class PersistenceRuleV10 : PersistenceBlockV10
{
    public double ThicknessPt { get; set; } = 1;
    public string ColorHex { get; set; } = "#FF808080";
}

internal sealed class PersistencePluginBlockV10 : PersistenceBlockV10
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    public PersistenceFallbackV10? Fallback { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceRunV10
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public PersistencePluginInlineV10? PluginContent { get; set; }
    public PersistenceTextStyleV10 Style { get; set; } = new();
    public List<PersistenceInlineMarkV10> Marks { get; set; } = [];
}

internal sealed class PersistenceInlineMarkV10
{
    public Guid Id { get; set; }
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
}

internal sealed class PersistencePluginInlineV10
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    public PersistenceFallbackV10? Fallback { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceFallbackV10
{
    public string Label { get; set; } = "Plug-in content";
    public string? PlainText { get; set; }
    public Guid? PreviewAssetId { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistencePluginStateV10
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceQuarantineV10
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
    public PersistenceFallbackV10? Fallback { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistenceDocumentSettingsV10
{
    public string DefaultFontFamily { get; set; } = TextStyle.DefaultFontFamily;
    public double DefaultFontSizePt { get; set; } = TextStyle.DefaultFontSizePt;
    public bool SpellCheckEnabled { get; set; } = true;
    public bool CreateBackupOnSave { get; set; } = true;
    [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

internal sealed class PersistencePageSettingsV10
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

internal sealed class PersistenceTextStyleV10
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

internal sealed class PersistenceParagraphStyleV10
{
    public ParagraphAlignment Alignment { get; set; }
    public double SpaceBeforePt { get; set; }
    public double SpaceAfterPt { get; set; } = 6;
    public double LineSpacing { get; set; } = 1.15;
    public double FirstLineIndentMm { get; set; }
    public double LeftIndentMm { get; set; }
    public double RightIndentMm { get; set; }
}
