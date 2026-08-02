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
                ["alignment"] = math.Alignment.ToString()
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
                : BlockAlignment.Center
        };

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

    private static string ReadString(JsonObject data, string property, string fallback)
        => data[property]?.GetValue<string>() ?? fallback;

    private static string TrimFallback(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return text.Length >= 2 && text[0] == '$' && text[^1] == '$' ? text[1..^1] : text;
    }
}
