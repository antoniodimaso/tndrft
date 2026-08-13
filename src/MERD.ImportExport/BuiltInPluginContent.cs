using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.ImportExport;

internal static class BuiltInPluginContent
{
    public const string MathPluginId = "antoniodim.merd.math";
    public const string MediaPluginId = "antoniodim.merd.media";
    public const string DictionaryPluginId = "antoniodim.merd.dictionary";
    public const string CodePluginId = "antoniodim.merd.code";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static PluginBlock MathBlock(string latex) => new()
    {
        PluginId = MathPluginId,
        TypeId = "formula",
        SchemaVersion = 1,
        Data = PluginPayload.FromJsonObject(new JsonObject
        {
            ["latex"] = latex,
            ["displayMode"] = true,
            ["alignment"] = "Center"
        }),
        Fallback = new PluginContentFallback { Label = "Math Formula", PlainText = latex }
    };

    public static InlineRun InlineMath(string latex, TextStyle? style = null) => new()
    {
        PluginContent = new PluginInlineContent
        {
            PluginId = MathPluginId,
            TypeId = "formula",
            SchemaVersion = 1,
            Data = PluginPayload.FromJsonObject(new JsonObject { ["latex"] = latex }),
            Fallback = new PluginContentFallback { Label = "Inline Math", PlainText = $"${latex}$" }
        },
        Style = style ?? new TextStyle()
    };

    public static PluginBlock Image(Guid assetId, string alt, string? caption = null) => new()
    {
        PluginId = MediaPluginId,
        TypeId = "image",
        SchemaVersion = 1,
        Data = PluginPayload.FromJsonObject(new JsonObject
        {
            ["assetId"] = assetId.ToString("D"),
            ["widthMm"] = 120,
            ["heightMm"] = 80,
            ["alignment"] = "Center",
            ["alt"] = alt,
            ["caption"] = caption,
            ["preserveAspectRatio"] = true
        }),
        AssetIds = assetId == Guid.Empty ? [] : [assetId],
        Fallback = new PluginContentFallback { Label = "Image", PlainText = caption ?? alt }
    };

    public static PluginBlock Code(string text, ParagraphStyle? style = null) => new()
    {
        PluginId = CodePluginId,
        TypeId = "code",
        SchemaVersion = 1,
        Data = PluginPayload.FromJsonObject(new JsonObject
        {
            ["text"] = text,
            ["style"] = JsonSerializer.SerializeToNode(style ?? new ParagraphStyle(), Json)
        }),
        Fallback = new PluginContentFallback { Label = "Code Block", PlainText = text }
    };

    public static bool Is(PluginBlock block, string pluginId, string typeId)
        => string.Equals(block.PluginId, pluginId, StringComparison.Ordinal)
           && string.Equals(block.TypeId, typeId, StringComparison.Ordinal);

    public static string Text(PluginBlock block, string property = "text")
        => block.Data[property]?.GetValue<string>() ?? block.Fallback?.PlainText ?? string.Empty;

    public static Guid AssetId(PluginBlock block)
        => Guid.TryParse(block.Data["assetId"]?.GetValue<string>(), out var id)
            ? id
            : block.AssetIds.FirstOrDefault();
}
