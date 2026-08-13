using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using static MERD.Avalonia.Editor.TiptapStyleMapper;

namespace MERD.Avalonia.Editor;

/// <summary>Maps text, hard breaks, marks, and plug-in inline content.</summary>
internal sealed class TiptapInlineMapper(TiptapPluginContentMapper plugins)
{
    public JsonArray ToContent(IEnumerable<InlineRun> runs)
    {
        var content = new JsonArray();
        foreach (var run in runs)
        {
            if (run.PluginContent is { } pluginContent)
            {
                content.Add(plugins.ToPluginInlineNode(pluginContent));
                continue;
            }
            if (string.IsNullOrEmpty(run.Text)) continue;

            var marks = ToMarks(run.Style);
            var segments = run.Text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n').Split('\n');
            for (var index = 0; index < segments.Length; index++)
            {
                if (segments[index].Length != 0)
                {
                    var textNode = new JsonObject { ["type"] = "text", ["text"] = segments[index] };
                    if (marks.Count != 0) textNode["marks"] = marks.DeepClone();
                    content.Add(textNode);
                }
                if (index < segments.Length - 1) content.Add(new JsonObject { ["type"] = "hardBreak" });
            }
        }
        return content;
    }

    public ImmutableArray<InlineRun> Parse(JsonArray? content)
    {
        var runs = new List<InlineRun>();
        if (content is not null)
        {
            for (var index = 0; index < content.Count; index++)
            {
                if (content[index] is not JsonObject child)
                    throw new InvalidDataException($"Editor inline node {index + 1} is invalid.");
                var type = child["type"]?.GetValue<string>();
                if (type == "hardBreak")
                {
                    runs.Add(new InlineRun { Text = Environment.NewLine });
                    continue;
                }
                if (type == "pluginInline")
                {
                    runs.Add(new InlineRun { PluginContent = TiptapPluginContentMapper.FromPluginInlineNode(child) });
                    continue;
                }
                if (plugins.TryFromRegisteredPluginInline(type, child, out var registeredInline))
                {
                    runs.Add(registeredInline!);
                    continue;
                }
                if (type != "text")
                    throw new InvalidDataException($"Unsupported editor inline type '{type ?? "<missing>"}' at position {index + 1}.");
                runs.Add(new InlineRun
                {
                    Text = child["text"]?.GetValue<string>() ?? string.Empty,
                    Style = ParseTextStyle(child["marks"] as JsonArray)
                });
            }
        }
        if (runs.Count == 0) runs.Add(new InlineRun());
        return runs.ToImmutableArray();
    }
}
