using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.Plugin.Media;

internal static class CanvasContentAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static PluginBlock? Project(DocumentBlock block)
    {
        if (block is not DrawingBlock drawing) return null;
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["widthMm"] = drawing.WidthMm,
                ["heightMm"] = drawing.HeightMm,
                ["alignment"] = drawing.Alignment.ToString(),
                ["backgroundHex"] = drawing.BackgroundHex,
                ["strokes"] = JsonSerializer.SerializeToNode(drawing.Strokes, Json)
            },
            Fallback = new PluginContentFallback { Label = "Canvas" }
        };
    }

    public static DocumentBlock Materialize(PluginBlock block)
        => new DrawingBlock
        {
            Id = block.Id,
            WidthMm = ReadDouble(block.Data, "widthMm", 150),
            HeightMm = ReadDouble(block.Data, "heightMm", 85),
            Alignment = Enum.TryParse<BlockAlignment>(block.Data["alignment"]?.GetValue<string>(), true, out var alignment)
                ? alignment
                : BlockAlignment.Center,
            BackgroundHex = block.Data["backgroundHex"]?.GetValue<string>() ?? "#FFFFFFFF",
            Strokes = block.Data["strokes"]?.Deserialize<List<DrawingStroke>>(Json) ?? []
        };

    private static double ReadDouble(JsonObject data, string property, double fallback)
    {
        var value = data[property]?.GetValue<double?>();
        return value is double number && double.IsFinite(number) ? number : fallback;
    }
}
