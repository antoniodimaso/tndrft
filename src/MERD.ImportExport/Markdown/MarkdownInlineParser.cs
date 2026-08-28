using MERD.Domain.Blocks;
using MERD.Domain.Styling;
using MERD.ImportExport.Contracts;

namespace MERD.ImportExport.Markdown;

internal static class MarkdownInlineParser
{
    public static string ToMarkdown(
        IEnumerable<InlineRun> runs,
        IReadOnlyDictionary<(string PluginId, string TypeId), MerdMarkdownProjection>? projections = null)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var run in runs)
        {
            if (run.PluginContent is { } plugin)
            {
                MerdMarkdownProjection? projection = null;
                if (projections is not null)
                    projections.TryGetValue((plugin.PluginId, plugin.TypeId), out projection);
                var exchange = new MerdExchangePluginContent(
                    plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds,
                    plugin.Fallback is null ? null : new MerdExchangeFallback(
                        plugin.Fallback.Label, plugin.Fallback.PlainText, plugin.Fallback.PreviewAssetId),
                    plugin.ExtensionData);
                if (projection?.RenderInline is { } render && render(exchange) is { } rendered)
                {
                    builder.Append(rendered);
                    continue;
                }
                builder.Append(MarkdownEscaping.Text(plugin.Fallback?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]"));
                continue;
            }

            var value = MarkdownEscaping.Text(run.Text);
            if (run.Style.Code)
            {
                builder.Append('`').Append(value.Replace("`", "\\`", StringComparison.Ordinal)).Append('`');
                continue;
            }
            if (run.Style.Strikethrough)
            {
                value = $"~~{value}~~";
            }
            if (run.Style.Italic)
            {
                value = $"*{value}*";
            }
            if (run.Style.Bold)
            {
                value = $"**{value}**";
            }
            builder.Append(ApplyMarkProjections(value, run, projections));
        }
        return builder.ToString();
    }

    private static string ApplyMarkProjections(
        string value,
        InlineRun run,
        IReadOnlyDictionary<(string PluginId, string TypeId), MerdMarkdownProjection>? projections)
    {
        if (projections is null || run.Marks.IsDefaultOrEmpty) return value;
        var rendered = value;
        foreach (var mark in run.Marks)
        {
            projections.TryGetValue((mark.PluginId, mark.TypeId), out var projection);
            var exchange = new MerdExchangeInlineMark(
                mark.Id, mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload);
            if (projection?.RenderMark?.Invoke(exchange, rendered) is { } projected)
                rendered = projected;
        }
        return rendered;
    }

}
