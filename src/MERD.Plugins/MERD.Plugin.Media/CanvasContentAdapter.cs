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
                ["caption"] = drawing.Caption,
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
            Caption = block.Data["caption"]?.GetValue<string>(),
            Strokes = block.Data["strokes"]?.Deserialize<List<DrawingStroke>>(Json) ?? []
        };

    public static JsonObject ToEditor(PluginBlock block)
    {
        var strokes = block.Data["strokes"]?.Deserialize<List<DrawingStroke>>(Json) ?? [];
        return new JsonObject
        {
            ["type"] = "drawingBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["widthMm"] = ReadDouble(block.Data, "widthMm", 150),
                ["heightMm"] = ReadDouble(block.Data, "heightMm", 85),
                ["align"] = (block.Data["alignment"]?.GetValue<string>() ?? "center").ToLowerInvariant(),
                ["background"] = ToCssColor(block.Data["backgroundHex"]?.GetValue<string>()),
                ["caption"] = block.Data["caption"]?.GetValue<string>(),
                ["strokes"] = new JsonArray(strokes.Select(stroke => (JsonNode)new JsonObject
                {
                    ["color"] = ToCssColor(stroke.ColorHex),
                    ["thicknessMm"] = stroke.ThicknessMm,
                    ["points"] = new JsonArray(stroke.Points.Select(point => (JsonNode)new JsonObject
                    {
                        ["x"] = point.X,
                        ["y"] = point.Y
                    }).ToArray())
                }).ToArray())
            }
        };
    }

    public static PluginBlock FromEditor(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var strokes = new List<DrawingStroke>();
        foreach (var item in (attrs?["strokes"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            strokes.Add(new DrawingStroke
            {
                ColorHex = ToArgbColor(item["color"]?.GetValue<string>()),
                ThicknessMm = ReadDouble(item, "thicknessMm", 0.7),
                Points = (item["points"] as JsonArray)?.OfType<JsonObject>()
                    .Select(point => new NormalizedPoint(
                        Math.Clamp(ReadDouble(point, "x", 0), 0, 1),
                        Math.Clamp(ReadDouble(point, "y", 0), 0, 1)))
                    .ToList() ?? []
            });
        }
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["widthMm"] = ReadDouble(attrs, "widthMm", 150),
                ["heightMm"] = ReadDouble(attrs, "heightMm", 85),
                ["alignment"] = attrs?["align"]?.GetValue<string>() ?? "center",
                ["backgroundHex"] = ToArgbColor(attrs?["background"]?.GetValue<string>()),
                ["caption"] = attrs?["caption"]?.GetValue<string>(),
                ["strokes"] = JsonSerializer.SerializeToNode(strokes, Json)
            },
            Fallback = new PluginContentFallback { Label = "Canvas" }
        };
    }

    private static double ReadDouble(JsonObject? data, string property, double fallback)
    {
        var value = data?[property]?.GetValue<double?>();
        return value is double number && double.IsFinite(number) ? number : fallback;
    }

    private static string ToCssColor(string? value)
        => value is { Length: 9 } && value[0] == '#' ? $"#{value[3..]}" : value ?? "#ffffff";

    private static string ToArgbColor(string? value)
        => value is { Length: 7 } && value[0] == '#' ? $"#FF{value[1..]}" : value ?? "#FFFFFFFF";
}
