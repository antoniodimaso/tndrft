using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MERD.Domain.Blocks;

public sealed class PluginBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Plugin;
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    public PluginContentFallback? Fallback { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public sealed class PluginInlineContent
{
    public string PluginId { get; set; } = string.Empty;
    public string TypeId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonObject Data { get; set; } = [];
    public List<Guid> AssetIds { get; set; } = [];
    public PluginContentFallback? Fallback { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public sealed class PluginContentFallback
{
    public string Label { get; set; } = "Plug-in content";
    public string? PlainText { get; set; }
    public Guid? PreviewAssetId { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
