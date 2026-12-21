using System.Collections.Immutable;
using System.Text.Json.Nodes;
using tndrft.Domain.Blocks;
using static tndrft.Avalonia.Editor.TiptapStyleMapper;

namespace tndrft.Avalonia.Editor;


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
            foreach (var annotation in run.Marks)
            {
                marks.Add(TiptapStyleMapper.ToPluginMark(annotation));
            }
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
                    runs.Add(InlineRun.FromText(Environment.NewLine));
                    continue;
                }
                if (type == "pluginInline")
                {
                    runs.Add(InlineRun.Create(
                        Guid.NewGuid(), string.Empty, tndrft.Domain.Styling.TextStyle.Default,
                        TiptapPluginContentMapper.FromPluginInlineNode(child)));
                    continue;
                }
                if (plugins.TryFromRegisteredPluginInline(type, child, out var registeredInline))
                {
                    runs.Add(registeredInline!);
                    continue;
                }
                if (type != "text")
                    throw new InvalidDataException($"Unsupported editor inline type '{type ?? "<missing>"}' at position {index + 1}.");
                var style = ParseTextStyle(child["marks"] as JsonArray, out var annotations);
                runs.Add(InlineRun.Create(
                    Guid.NewGuid(),
                    child["text"]?.GetValue<string>() ?? string.Empty,
                    style,
                    marks: annotations));
            }
        }
        if (runs.Count == 0) runs.Add(InlineRun.FromText(string.Empty));
        return runs.ToImmutableArray();
    }
}
