using System.Text.Json;
using System.Text.Json.Nodes;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Media;

internal static class CanvasContentAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static PluginPayload ToEditor(PluginContentValue block)
    {
        var data = block.Data.ToJsonObject();
        var strokes = ReadStrokes(data["strokes"]);
        return PluginPayload.FromJsonObject(new JsonObject
        {
            ["type"] = "drawingBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["widthMm"] = ReadDouble(data, "widthMm", 150),
                ["heightMm"] = ReadDouble(data, "heightMm", 85),
                ["align"] = (data["alignment"]?.GetValue<string>() ?? "center").ToLowerInvariant(),
                ["background"] = ToCssColor(data["backgroundHex"]?.GetValue<string>()),
                ["caption"] = data["caption"]?.GetValue<string>(),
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
        });
    }

    public static PluginContentValue FromEditor(PluginPayload editorNode)
    {
        var node = editorNode.ToJsonObject();
        var attrs = node["attrs"] as JsonObject;
        var strokes = new List<DrawingStroke>();
        var strokeNodes = attrs?["strokes"] as JsonArray ?? [];
        if (strokeNodes.Count > MediaContentValidator.MaxStrokes)
        {
            throw new InvalidDataException($"A drawing cannot contain more than {MediaContentValidator.MaxStrokes} strokes.");
        }
        var totalPoints = 0;
        foreach (var item in strokeNodes.OfType<JsonObject>())
        {
            var pointNodes = item["points"] as JsonArray ?? [];
            if (pointNodes.Count > MediaContentValidator.MaxPointsPerStroke)
            {
                throw new InvalidDataException($"A drawing stroke cannot contain more than {MediaContentValidator.MaxPointsPerStroke} points.");
            }
            totalPoints += pointNodes.Count;
            if (totalPoints > MediaContentValidator.MaxPoints)
            {
                throw new InvalidDataException($"A drawing cannot contain more than {MediaContentValidator.MaxPoints} points.");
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
        var id = Guid.TryParse(attrs?["blockId"]?.GetValue<string>(), out var blockId) ? blockId : Guid.NewGuid();
        return new PluginContentValue(
            id,
            PluginPayload.FromJsonObject(new JsonObject
            {
                ["widthMm"] = ReadDouble(attrs, "widthMm", 150),
                ["heightMm"] = ReadDouble(attrs, "heightMm", 85),
                ["alignment"] = attrs?["align"]?.GetValue<string>() ?? "center",
                ["backgroundHex"] = ToArgbColor(attrs?["background"]?.GetValue<string>()),
                ["caption"] = attrs?["caption"]?.GetValue<string>(),
                ["strokes"] = JsonSerializer.SerializeToNode(strokes, Json)
            }),
            [],
            new PluginRecoveryPresentation("Canvas"));
    }

    private static List<DrawingStroke> ReadStrokes(JsonNode? node)
    {
        var strokes = node?.Deserialize<List<DrawingStroke>>(Json) ?? [];
        if (strokes.Count > MediaContentValidator.MaxStrokes)
        {
            throw new InvalidDataException($"A drawing cannot contain more than {MediaContentValidator.MaxStrokes} strokes.");
        }

        var totalPoints = 0;
        foreach (var stroke in strokes)
        {
            if (stroke.Points.Count > MediaContentValidator.MaxPointsPerStroke)
            {
                throw new InvalidDataException($"A drawing stroke cannot contain more than {MediaContentValidator.MaxPointsPerStroke} points.");
            }
            totalPoints += stroke.Points.Count;
        }
        if (totalPoints > MediaContentValidator.MaxPoints)
        {
            throw new InvalidDataException($"A drawing cannot contain more than {MediaContentValidator.MaxPoints} points.");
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

internal sealed class DrawingStroke
{
    public string ColorHex { get; set; } = "#FF111111";
    public double ThicknessMm { get; set; } = 0.7d;
    public List<NormalizedPoint> Points { get; set; } = [];
}

internal readonly record struct NormalizedPoint(double X, double Y);
