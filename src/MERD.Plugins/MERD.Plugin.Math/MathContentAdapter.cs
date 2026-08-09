using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.Plugin.Math;

internal static class MathContentAdapter
{
    public static PluginBlock? ProjectBlock(DocumentBlock block)
    {
        if (block is not MathBlock math) return null;
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["latex"] = math.Latex,
                ["displayMode"] = math.DisplayMode,
                ["alignment"] = math.Alignment.ToString(),
                ["caption"] = math.Caption
            },
            Fallback = new PluginContentFallback { Label = "Math Formula", PlainText = math.Latex }
        };
    }

    public static DocumentBlock MaterializeBlock(PluginBlock block)
        => new MathBlock
        {
            Id = block.Id,
            Latex = ReadString(block.Data, "latex", block.Fallback?.PlainText ?? string.Empty),
            DisplayMode = block.Data["displayMode"]?.GetValue<bool?>() ?? true,
            Alignment = Enum.TryParse<BlockAlignment>(block.Data["alignment"]?.GetValue<string>(), true, out var alignment)
                ? alignment
                : BlockAlignment.Center,
            Caption = block.Data["caption"]?.GetValue<string>()
        };

    public static JsonObject ToEditorBlock(PluginBlock block)
        => new()
        {
            ["type"] = "mathBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["latex"] = ReadString(block.Data, "latex", block.Fallback?.PlainText ?? string.Empty),
                ["displayMode"] = block.Data["displayMode"]?.GetValue<bool?>() ?? true,
                ["align"] = ReadString(block.Data, "alignment", "Center").ToLowerInvariant(),
                ["caption"] = block.Data["caption"]?.GetValue<string>()
            }
        };

    public static PluginBlock FromEditorBlock(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var latex = attrs?["latex"]?.GetValue<string>() ?? string.Empty;
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["latex"] = latex,
                ["displayMode"] = attrs?["displayMode"]?.GetValue<bool?>() ?? true,
                ["alignment"] = attrs?["align"]?.GetValue<string>() ?? "center",
                ["caption"] = attrs?["caption"]?.GetValue<string>()
            },
            Fallback = new PluginContentFallback { Label = "Math Formula", PlainText = latex }
        };
    }

    public static PluginInlineContent? ProjectInline(InlineRun run)
    {
        if (!run.IsMath) return null;
        return new PluginInlineContent
        {
            Data = new JsonObject { ["latex"] = run.MathLatex },
            Fallback = new PluginContentFallback { Label = "Inline Math", PlainText = $"${run.MathLatex}$" }
        };
    }

    public static InlineRun MaterializeInline(PluginInlineContent content)
        => new() { MathLatex = ReadString(content.Data, "latex", TrimFallback(content.Fallback?.PlainText)) };

    public static JsonObject ToEditorInline(PluginInlineContent content)
        => new()
        {
            ["type"] = "inlineMath",
            ["attrs"] = new JsonObject
            {
                ["latex"] = ReadString(content.Data, "latex", TrimFallback(content.Fallback?.PlainText))
            }
        };

    public static PluginInlineContent FromEditorInline(JsonObject node)
    {
        var latex = (node["attrs"] as JsonObject)?["latex"]?.GetValue<string>()?.Trim() ?? string.Empty;
        return new PluginInlineContent
        {
            Data = new JsonObject { ["latex"] = latex },
            Fallback = new PluginContentFallback { Label = "Inline Math", PlainText = $"${latex}$" }
        };
    }

    private static string ReadString(JsonObject data, string property, string fallback)
        => data[property]?.GetValue<string>() ?? fallback;

    private static string TrimFallback(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return text.Length >= 2 && text[0] == '$' && text[^1] == '$' ? text[1..^1] : text;
    }
}
