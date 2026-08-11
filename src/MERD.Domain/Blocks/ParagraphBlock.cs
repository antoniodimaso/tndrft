using System.Text.Json.Serialization;
using MERD.Domain.Styling;

namespace MERD.Domain.Blocks;

public sealed class ParagraphBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Paragraph;
    public ParagraphRole Role { get; set; } = ParagraphRole.Normal;
    public ParagraphStyle Style { get; set; } = new();
    public List<InlineRun> Runs { get; set; } = [new InlineRun()];

    public string PlainText => string.Concat(Runs.Select(run =>
        run.PluginContent is { } plugin
            ? plugin.Fallback?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]"
            : run.IsMath
                ? $"${run.MathLatex}$"
                : run.Text));

    public static ParagraphBlock FromText(string text, ParagraphRole role = ParagraphRole.Normal)
        => new()
        {
            Role = role,
            Runs = [new InlineRun { Text = text }]
        };
}

public sealed class InlineRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = string.Empty;
    public string? MathLatex { get; set; }
    public PluginInlineContent? PluginContent { get; set; }
    public TextStyle Style { get; set; } = new();

    [JsonIgnore]
    public bool IsMath => PluginContent is null && !string.IsNullOrWhiteSpace(MathLatex);

    [JsonIgnore]
    public bool IsPluginContent => PluginContent is not null;
}
