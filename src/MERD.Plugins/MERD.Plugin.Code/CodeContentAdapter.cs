using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;

namespace MERD.Plugin.Code;

internal static class CodeContentAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128 };

    public static PluginBlock? Project(DocumentBlock block)
    {
        if (block is not ParagraphBlock { Role: ParagraphRole.Code } paragraph) return null;
        var text = string.Concat(paragraph.Runs.Select(run => run.Text));
        return new PluginBlock
        {
            Data = new JsonObject
            {
                ["text"] = text,
                ["style"] = JsonSerializer.SerializeToNode(paragraph.Style, Json)
            },
            Fallback = new PluginContentFallback { Label = "Code Block", PlainText = text }
        };
    }

    public static DocumentBlock Materialize(PluginBlock block)
        => new ParagraphBlock
        {
            Id = block.Id,
            Role = ParagraphRole.Code,
            Style = block.Data["style"]?.Deserialize<ParagraphStyle>(Json) ?? new ParagraphStyle(),
            Runs = [new InlineRun
            {
                Text = block.Data["text"]?.GetValue<string>() ?? block.Fallback?.PlainText ?? string.Empty
            }]
        };
}
