using System.Collections.Immutable;
using MERD.Domain.Styling;

namespace MERD.Domain.Blocks;

public sealed record ParagraphBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Paragraph;
    public ParagraphRole Role { get; init; } = ParagraphRole.Normal;
    public ParagraphStyle Style { get; init; } = new();
    public ImmutableArray<InlineRun> Runs { get; init; } = [new InlineRun()];

    public string PlainText => string.Concat(Runs.Select(run =>
        run.PluginContent is { } plugin ? plugin.Fallback?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]" : run.Text));

    public static ParagraphBlock FromText(string text, ParagraphRole role = ParagraphRole.Normal)
        => new() { Role = role, Runs = [new InlineRun { Text = text }] };
}

public sealed record InlineRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Text { get; init; } = string.Empty;
    public PluginInlineContent? PluginContent { get; init; }
    public TextStyle Style { get; init; } = new();
    public bool IsPluginContent => PluginContent is not null;
}
