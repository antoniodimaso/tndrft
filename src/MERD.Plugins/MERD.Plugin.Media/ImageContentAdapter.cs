using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.Plugin.Media;

internal static class ImageContentAdapter
{
    public static PluginBlock? Project(DocumentBlock block)
    {
        if (block is not ImageBlock image) return null;
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["assetId"] = image.AssetId.ToString("D"),
                ["widthMm"] = image.WidthMm,
                ["heightMm"] = image.HeightMm,
                ["alignment"] = image.Alignment.ToString(),
                ["alt"] = image.AltText,
                ["caption"] = image.Caption,
                ["preserveAspectRatio"] = image.PreserveAspectRatio
            },
            AssetIds = image.AssetId == Guid.Empty ? [] : [image.AssetId],
            Fallback = new PluginContentFallback { Label = "Image", PlainText = image.Caption ?? image.AltText }
        };
    }

    public static DocumentBlock Materialize(PluginBlock block)
        => new ImageBlock
        {
            Id = block.Id,
            AssetId = Guid.TryParse(block.Data["assetId"]?.GetValue<string>(), out var assetId)
                ? assetId
                : block.AssetIds.FirstOrDefault(),
            WidthMm = ReadDouble(block.Data, "widthMm", 120),
            HeightMm = ReadDouble(block.Data, "heightMm", 80),
            Alignment = ParseAlignment(block.Data["alignment"]?.GetValue<string>()),
            AltText = block.Data["alt"]?.GetValue<string>() ?? string.Empty,
            Caption = block.Data["caption"]?.GetValue<string>(),
            PreserveAspectRatio = block.Data["preserveAspectRatio"]?.GetValue<bool?>() ?? true
        };

    public static JsonObject ToEditor(PluginBlock block)
        => new()
        {
            ["type"] = "merdImage",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["assetId"] = block.Data["assetId"]?.GetValue<string>() ?? block.AssetIds.FirstOrDefault().ToString("D"),
                ["widthMm"] = ReadDouble(block.Data, "widthMm", 120),
                ["heightMm"] = ReadDouble(block.Data, "heightMm", 80),
                ["align"] = (block.Data["alignment"]?.GetValue<string>() ?? "center").ToLowerInvariant(),
                ["alt"] = block.Data["alt"]?.GetValue<string>() ?? string.Empty,
                ["caption"] = block.Data["caption"]?.GetValue<string>(),
                ["preserveAspectRatio"] = block.Data["preserveAspectRatio"]?.GetValue<bool?>() ?? true
            }
        };

    public static PluginBlock FromEditor(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var assetId = Guid.TryParse(attrs?["assetId"]?.GetValue<string>(), out var parsed) ? parsed : Guid.Empty;
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["assetId"] = assetId.ToString("D"),
                ["widthMm"] = ReadDouble(attrs, "widthMm", 120),
                ["heightMm"] = ReadDouble(attrs, "heightMm", 80),
                ["alignment"] = attrs?["align"]?.GetValue<string>() ?? "center",
                ["alt"] = attrs?["alt"]?.GetValue<string>() ?? string.Empty,
                ["caption"] = attrs?["caption"]?.GetValue<string>(),
                ["preserveAspectRatio"] = attrs?["preserveAspectRatio"]?.GetValue<bool?>() ?? true
            },
            AssetIds = assetId == Guid.Empty ? [] : [assetId],
            Fallback = new PluginContentFallback
            {
                Label = "Image",
                PlainText = attrs?["caption"]?.GetValue<string>() ?? attrs?["alt"]?.GetValue<string>()
            }
        };
    }

    private static double ReadDouble(JsonObject? data, string property, double fallback)
    {
        var value = data?[property]?.GetValue<double?>();
        return value is double number && double.IsFinite(number) ? number : fallback;
    }

    private static BlockAlignment ParseAlignment(string? value)
        => Enum.TryParse<BlockAlignment>(value, true, out var alignment) ? alignment : BlockAlignment.Center;
}
