using System.Collections.Immutable;
using MERD.Domain.Styling;

namespace MERD.Domain.Blocks;

public sealed record ParagraphBlock : DocumentBlock
{
    internal ParagraphBlock() { }

    public override BlockKind Kind => BlockKind.Paragraph;
    public ParagraphRole Role { get; internal init; } = ParagraphRole.Normal;
    public ParagraphStyle Style { get; internal init; } = new();
    public ImmutableArray<InlineRun> Runs { get; internal init; } = [new InlineRun()];

    public string PlainText => string.Concat(Runs.Select(run =>
        run.PluginContent is { } plugin ? plugin.Fallback?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]" : run.Text));

    public static ParagraphBlock FromText(string text, ParagraphRole role = ParagraphRole.Normal)
        => new() { Role = role, Runs = [new InlineRun { Text = text }] };
}

public sealed record InlineRun
{
    internal InlineRun() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public string Text { get; internal init; } = string.Empty;
    public PluginInlineContent? PluginContent { get; internal init; }
    public TextStyle Style { get; internal init; } = new();
    public bool IsPluginContent => PluginContent is not null;
}
