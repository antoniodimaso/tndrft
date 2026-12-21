using System.Collections.Immutable;
using System.Text.Json.Nodes;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Media;

internal static class ImageContentAdapter
{
    public static PluginPayload ToEditor(PluginContentValue block)
    {
        var data = block.Data.ToJsonObject();
        return PluginPayload.FromJsonObject(new JsonObject
        {
            ["type"] = "documentImage",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["assetId"] = data["assetId"]?.GetValue<string>() ?? block.AssetIds.FirstOrDefault().ToString("D"),
                ["widthMm"] = ReadDouble(data, "widthMm", 120),
                ["heightMm"] = ReadDouble(data, "heightMm", 80),
                ["align"] = (data["alignment"]?.GetValue<string>() ?? "center").ToLowerInvariant(),
                ["alt"] = data["alt"]?.GetValue<string>() ?? string.Empty,
                ["caption"] = data["caption"]?.GetValue<string>(),
                ["preserveAspectRatio"] = data["preserveAspectRatio"]?.GetValue<bool?>() ?? true
            }
        });
    }

    public static PluginContentValue FromEditor(PluginPayload editorNode)
    {
        var node = editorNode.ToJsonObject();
        var attrs = node["attrs"] as JsonObject;
        var assetId = Guid.TryParse(attrs?["assetId"]?.GetValue<string>(), out var parsed) ? parsed : Guid.Empty;
        var id = Guid.TryParse(attrs?["blockId"]?.GetValue<string>(), out var blockId) ? blockId : Guid.NewGuid();
        var data = new JsonObject
        {
            ["assetId"] = assetId.ToString("D"),
            ["widthMm"] = ReadDouble(attrs, "widthMm", 120),
            ["heightMm"] = ReadDouble(attrs, "heightMm", 80),
            ["alignment"] = attrs?["align"]?.GetValue<string>() ?? "center",
            ["alt"] = attrs?["alt"]?.GetValue<string>() ?? string.Empty,
            ["caption"] = attrs?["caption"]?.GetValue<string>(),
            ["preserveAspectRatio"] = attrs?["preserveAspectRatio"]?.GetValue<bool?>() ?? true
        };
        return new PluginContentValue(
            id, PluginPayload.FromJsonObject(data), assetId == Guid.Empty ? [] : [assetId],
            new PluginRecoveryPresentation("Image", attrs?["caption"]?.GetValue<string>() ?? attrs?["alt"]?.GetValue<string>()));
    }

    private static double ReadDouble(JsonObject? data, string property, double fallback)
    {
        var value = data?[property]?.GetValue<double?>();
        return value is double number && double.IsFinite(number) ? number : fallback;
    }
}
