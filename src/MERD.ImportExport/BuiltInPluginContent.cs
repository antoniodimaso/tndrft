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

    public static PluginBlock MathBlock(string latex) => PluginBlock.Create(
        MathPluginId,
        "formula",
        1,
        PluginPayload.FromJsonObject(new JsonObject
        {
            ["latex"] = latex,
            ["displayMode"] = true,
            ["alignment"] = "Center"
        }),
        fallback: PluginContentFallback.Create("Math Formula", latex));

    public static InlineRun InlineMath(string latex, TextStyle? style = null)
        => InlineRun.Create(
            Guid.NewGuid(),
            string.Empty,
            style ?? TextStyle.Default,
            PluginInlineContent.Create(
                MathPluginId,
                "formula",
                1,
                PluginPayload.FromJsonObject(new JsonObject { ["latex"] = latex }),
                fallback: PluginContentFallback.Create("Inline Math", $"${latex}$")));

    public static PluginBlock Image(Guid assetId, string alt, string? caption = null) => PluginBlock.Create(
        MediaPluginId,
        "image",
        1,
        PluginPayload.FromJsonObject(new JsonObject
        {
            ["assetId"] = assetId.ToString("D"),
            ["widthMm"] = 120,
            ["heightMm"] = 80,
            ["alignment"] = "Center",
            ["alt"] = alt,
            ["caption"] = caption,
            ["preserveAspectRatio"] = true
        }),
        assetId == Guid.Empty ? [] : [assetId],
        PluginContentFallback.Create("Image", caption ?? alt));

    public static PluginBlock Code(string text, ParagraphStyle? style = null) => PluginBlock.Create(
        CodePluginId,
        "code",
        1,
        PluginPayload.FromJsonObject(new JsonObject
        {
            ["text"] = text,
            ["style"] = JsonSerializer.SerializeToNode(style ?? ParagraphStyle.Default, Json)
        }),
        fallback: PluginContentFallback.Create("Code Block", text));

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
