using System.Text.Json.Serialization;

namespace MERD.Domain.Blocks;

public sealed class DefinitionBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Definition;

    public string Term { get; set; } = "Definition";

    public List<DocumentBlock> Blocks { get; set; } = [ParagraphBlock.FromText(string.Empty)];

    [JsonIgnore]
    public string PlainText => string.Join(
        Environment.NewLine,
        Blocks.SelectMany(GetPlainTextLines).Where(line => !string.IsNullOrWhiteSpace(line)));

    private static IEnumerable<string> GetPlainTextLines(DocumentBlock block)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                yield return paragraph.PlainText;
                yield break;

            case ListBlock list:
                foreach (var item in list.Items)
                {
                    yield return string.Concat(item.Runs.Select(run => run.PluginContent is { } plugin ? plugin.Fallback?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]" : run.IsMath ? $"${run.MathLatex}$" : run.Text));
                }
                yield break;

            case MathBlock math:
                yield return math.Latex;
                yield break;

            case ImageBlock image when !string.IsNullOrWhiteSpace(image.Caption):
                yield return image.Caption!;
                yield break;

            case DefinitionBlock nested:
                yield return nested.PlainText;
                yield break;

            case PluginBlock plugin:
                yield return plugin.Fallback?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]";
                yield break;
        }
    }
}
