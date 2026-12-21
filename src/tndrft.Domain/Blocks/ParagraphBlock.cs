using System.Collections.Immutable;
using tndrft.Domain.Styling;

namespace tndrft.Domain.Blocks;

public sealed record ParagraphBlock : DocumentBlock
{
    internal ParagraphBlock() { }

    public override BlockKind Kind => BlockKind.Paragraph;
    public ParagraphRole Role { get; internal init; } = ParagraphRole.Normal;
    public ParagraphStyle Style { get; internal init; } = new();
    public ImmutableArray<InlineRun> Runs { get; internal init; } = [new InlineRun()];

    public string PlainText => string.Concat(Runs.Select(run =>
        run.PluginContent is { } plugin ? plugin.RecoveryRepresentation?.PlainText ?? $"[{plugin.PluginId}:{plugin.TypeId}]" : run.Text));

    public static ParagraphBlock FromText(string text, ParagraphRole role = ParagraphRole.Normal)
        => new() { Role = role, Runs = [new InlineRun { Text = text }] };

    public static ParagraphBlock Create(
        Guid id,
        ParagraphRole role,
        ParagraphStyle style,
        IEnumerable<InlineRun> runs)
    {
        if (id == Guid.Empty) throw new ArgumentException("The block identifier cannot be empty.", nameof(id));
        if (!Enum.IsDefined(role)) throw new ArgumentOutOfRangeException(nameof(role));
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(runs);
        return new ParagraphBlock { Id = id, Role = role, Style = style, Runs = runs.ToImmutableArray() };
    }

    public static ParagraphBlock Create(
        ParagraphRole role,
        ParagraphStyle style,
        IEnumerable<InlineRun> runs)
        => Create(Guid.NewGuid(), role, style, runs);

    public ParagraphBlock WithRuns(IEnumerable<InlineRun> runs)
        => this with { Runs = runs.ToImmutableArray() };
    public ParagraphBlock WithRole(ParagraphRole role)
    {
        if (!Enum.IsDefined(role)) throw new ArgumentOutOfRangeException(nameof(role));
        return this with { Role = role };
    }
}

public sealed record InlineRun
{
    internal InlineRun() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public string Text { get; internal init; } = string.Empty;
    public PluginInlineContent? PluginContent { get; internal init; }
    public ImmutableArray<tndrft.Kernel.PluginInlineMark> Marks { get; internal init; } = [];
    public TextStyle Style { get; internal init; } = new();
    public bool IsPluginContent => PluginContent is not null;

    public static InlineRun Create(
        Guid id,
        string text,
        TextStyle style,
        PluginInlineContent? pluginContent = null,
        IEnumerable<tndrft.Kernel.PluginInlineMark>? marks = null)
    {
        if (id == Guid.Empty) throw new ArgumentException("The run identifier cannot be empty.", nameof(id));
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(style);
        return new InlineRun
        {
            Id = id,
            Text = text,
            Style = style,
            PluginContent = pluginContent,
            Marks = (marks ?? []).ToImmutableArray()
        };
    }

    public static InlineRun FromText(string text, TextStyle? style = null)
        => Create(Guid.NewGuid(), text, style ?? TextStyle.Default);

    public InlineRun WithId(Guid id)
        => Create(id, Text, Style, PluginContent, Marks);
    public InlineRun WithPluginContent(PluginInlineContent pluginContent)
        => Create(Id, Text, Style, pluginContent, Marks);
    public InlineRun WithMarks(IEnumerable<tndrft.Kernel.PluginInlineMark> marks)
        => Create(Id, Text, Style, PluginContent, marks);
    public InlineRun AsText(string text)
        => Create(Id, text, Style, null, Marks);
}
