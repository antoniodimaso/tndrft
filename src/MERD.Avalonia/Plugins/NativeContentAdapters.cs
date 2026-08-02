using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.Avalonia.Plugins;

internal static class NativeContentAdapters
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 128
    };

    public static PluginBlock? ProjectDefinition(DocumentBlock block)
    {
        if (block is not DefinitionBlock definition)
        {
            return null;
        }

        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["term"] = definition.Term,
                ["blocks"] = JsonSerializer.SerializeToNode(definition.Blocks, Json)
            },
            Fallback = new PluginContentFallback
            {
                Label = definition.Term,
                PlainText = definition.PlainText
            }
        };
    }

    public static DocumentBlock MaterializeDefinition(PluginBlock block)
        => new DefinitionBlock
        {
            Id = block.Id,
            Term = ReadString(block.Data, "term", block.Fallback?.Label ?? "Definition"),
            Blocks = Read<List<DocumentBlock>>(block.Data, "blocks") is { Count: > 0 } blocks
                ? blocks
                : [ParagraphBlock.FromText(string.Empty)]
        };

    public static PluginBlock? ProjectCanvas(DocumentBlock block)
    {
        if (block is not DrawingBlock drawing)
        {
            return null;
        }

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

    public static DocumentBlock MaterializeCanvas(PluginBlock block)
        => new DrawingBlock
        {
            Id = block.Id,
            WidthMm = ReadDouble(block.Data, "widthMm", 150),
            HeightMm = ReadDouble(block.Data, "heightMm", 85),
            Alignment = ReadEnum(block.Data, "alignment", BlockAlignment.Center),
            BackgroundHex = ReadString(block.Data, "backgroundHex", "#FFFFFFFF"),
            Strokes = Read<List<DrawingStroke>>(block.Data, "strokes") ?? []
        };

    public static PluginBlock? ProjectMath(DocumentBlock block)
    {
        if (block is not MathBlock math)
        {
            return null;
        }

        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["latex"] = math.Latex,
                ["displayMode"] = math.DisplayMode,
                ["alignment"] = math.Alignment.ToString()
            },
            Fallback = new PluginContentFallback
            {
                Label = "Math Formula",
                PlainText = math.Latex
            }
        };
    }

    public static DocumentBlock MaterializeMath(PluginBlock block)
        => new MathBlock
        {
            Id = block.Id,
            Latex = ReadString(block.Data, "latex", block.Fallback?.PlainText ?? string.Empty),
            DisplayMode = ReadBool(block.Data, "displayMode", true),
            Alignment = ReadEnum(block.Data, "alignment", BlockAlignment.Center)
        };

    public static PluginBlock? ProjectCode(DocumentBlock block)
    {
        if (block is not ParagraphBlock { Role: ParagraphRole.Code } paragraph)
        {
            return null;
        }

        var text = string.Concat(paragraph.Runs.Select(run => run.Text));
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["text"] = text,
                ["style"] = JsonSerializer.SerializeToNode(paragraph.Style, Json)
            },
            Fallback = new PluginContentFallback
            {
                Label = "Code Block",
                PlainText = text
            }
        };
    }

    public static DocumentBlock MaterializeCode(PluginBlock block)
        => new ParagraphBlock
        {
            Id = block.Id,
            Role = ParagraphRole.Code,
            Style = Read<ParagraphStyle>(block.Data, "style") ?? new ParagraphStyle(),
            Runs = [new InlineRun { Text = ReadString(block.Data, "text", block.Fallback?.PlainText ?? string.Empty) }]
        };

    public static PluginInlineContent? ProjectInlineMath(InlineRun run)
    {
        if (!run.IsMath)
        {
            return null;
        }

        return new PluginInlineContent
        {
            Data = new JsonObject { ["latex"] = run.MathLatex },
            Fallback = new PluginContentFallback
            {
                Label = "Inline Math",
                PlainText = $"${run.MathLatex}$"
            }
        };
    }

    public static InlineRun MaterializeInlineMath(PluginInlineContent content)
        => new()
        {
            MathLatex = ReadString(content.Data, "latex", TrimMathFallback(content.Fallback?.PlainText))
        };

    private static T? Read<T>(JsonObject data, string property)
        => data[property] is { } value ? value.Deserialize<T>(Json) : default;

    private static string ReadString(JsonObject data, string property, string fallback)
        => data[property]?.GetValue<string>() ?? fallback;

    private static double ReadDouble(JsonObject data, string property, double fallback)
    {
        var value = data[property]?.GetValue<double?>();
        return value is double number && double.IsFinite(number) ? number : fallback;
    }

    private static bool ReadBool(JsonObject data, string property, bool fallback)
        => data[property]?.GetValue<bool?>() ?? fallback;

    private static TEnum ReadEnum<TEnum>(JsonObject data, string property, TEnum fallback)
        where TEnum : struct, Enum
        => Enum.TryParse<TEnum>(data[property]?.GetValue<string>(), ignoreCase: true, out var value) ? value : fallback;

    private static string TrimMathFallback(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return text.Length >= 2 && text[0] == '$' && text[^1] == '$'
            ? text[1..^1]
            : text;
    }
}
