using tndrft.Domain.Blocks;
using tndrft.Domain.Styling;
using tndrft.ImportExport.Contracts;

namespace tndrft.ImportExport.Markdown;

internal static class MarkdownInlineParser
{
    public static string ToMarkdown(
        IEnumerable<InlineRun> runs,
        IReadOnlyDictionary<(string PluginId, string TypeId), MarkdownProjection>? projections = null)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var run in runs)
        {
            if (run.PluginContent is { } plugin)
            {
                MarkdownProjection? projection = null;
                if (projections is not null)
                    projections.TryGetValue((plugin.PluginId, plugin.TypeId), out projection);
                var exchange = new ExchangePluginContent(
                    plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds,
                    plugin.RecoveryRepresentation is null ? null : new ExchangePluginRecoveryRepresentation(
                        plugin.RecoveryRepresentation.Label, plugin.RecoveryRepresentation.PlainText, plugin.RecoveryRepresentation.PreviewAssetId),
                    plugin.ExtensionData);
                if (projection?.RenderInline is { } render && render(exchange) is { } rendered)
                {
                    builder.Append(rendered);
                    continue;
                }
                builder.Append(MarkdownEscaping.Text(plugin.RecoveryRepresentation?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]"));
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
        IReadOnlyDictionary<(string PluginId, string TypeId), MarkdownProjection>? projections)
    {
        if (projections is null || run.Marks.IsDefaultOrEmpty) return value;
        var rendered = value;
        foreach (var mark in run.Marks)
        {
            projections.TryGetValue((mark.PluginId, mark.TypeId), out var projection);
            var exchange = new ExchangeInlineMark(
                mark.Id, mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload);
            if (projection?.RenderMark?.Invoke(exchange, rendered) is { } projected)
                rendered = projected;
        }
        return rendered;
    }

}
