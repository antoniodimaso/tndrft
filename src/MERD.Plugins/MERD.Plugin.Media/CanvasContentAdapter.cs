using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;
using MERD.Domain.Validation;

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
    {
        var strokes = ReadStrokes(block.Data["strokes"]);
        return new DrawingBlock
        {
            Id = block.Id,
            WidthMm = ReadDouble(block.Data, "widthMm", 150),
            HeightMm = ReadDouble(block.Data, "heightMm", 85),
            Alignment = Enum.TryParse<BlockAlignment>(block.Data["alignment"]?.GetValue<string>(), true, out var alignment)
                ? alignment
                : BlockAlignment.Center,
            BackgroundHex = block.Data["backgroundHex"]?.GetValue<string>() ?? "#FFFFFFFF",
            Caption = block.Data["caption"]?.GetValue<string>(),
            Strokes = strokes
        };
    }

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
        var strokeNodes = attrs?["strokes"] as JsonArray ?? [];
        if (strokeNodes.Count > DomainRules.MaxDrawingStrokes)
        {
            throw new InvalidDataException($"A drawing cannot contain more than {DomainRules.MaxDrawingStrokes} strokes.");
        }
        var totalPoints = 0;
        foreach (var item in strokeNodes.OfType<JsonObject>())
        {
            var pointNodes = item["points"] as JsonArray ?? [];
            if (pointNodes.Count > DomainRules.MaxDrawingPointsPerStroke)
            {
                throw new InvalidDataException($"A drawing stroke cannot contain more than {DomainRules.MaxDrawingPointsPerStroke} points.");
            }
            totalPoints += pointNodes.Count;
            if (totalPoints > DomainRules.MaxDrawingPoints)
            {
                throw new InvalidDataException($"A drawing cannot contain more than {DomainRules.MaxDrawingPoints} points.");
            }
            strokes.Add(new DrawingStroke
            {
                ColorHex = ToArgbColor(item["color"]?.GetValue<string>()),
                ThicknessMm = ReadDouble(item, "thicknessMm", 0.7),
                Points = pointNodes.OfType<JsonObject>()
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

    private static List<DrawingStroke> ReadStrokes(JsonNode? node)
    {
        var strokes = node?.Deserialize<List<DrawingStroke>>(Json) ?? [];
        if (strokes.Count > DomainRules.MaxDrawingStrokes)
        {
            throw new InvalidDataException($"A drawing cannot contain more than {DomainRules.MaxDrawingStrokes} strokes.");
        }

        var totalPoints = 0;
        foreach (var stroke in strokes)
        {
            if (stroke.Points.Count > DomainRules.MaxDrawingPointsPerStroke)
            {
                throw new InvalidDataException($"A drawing stroke cannot contain more than {DomainRules.MaxDrawingPointsPerStroke} points.");
            }
            totalPoints += stroke.Points.Count;
        }
        if (totalPoints > DomainRules.MaxDrawingPoints)
        {
            throw new InvalidDataException($"A drawing cannot contain more than {DomainRules.MaxDrawingPoints} points.");
        }
        return strokes;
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
