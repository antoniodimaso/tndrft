using MERD.Domain.Styling;

namespace MERD.Domain.Blocks;

public sealed class ParagraphBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Paragraph;
    public ParagraphRole Role { get; set; } = ParagraphRole.Normal;
    public ParagraphStyle Style { get; set; } = new();
    public List<InlineRun> Runs { get; set; } = [new InlineRun()];

    public string PlainText => string.Concat(Runs.Select(run => run.Text));

    public static ParagraphBlock FromText(string text, ParagraphRole role = ParagraphRole.Normal)
        => new()
        {
            Role = role,
            Runs = [new InlineRun { Text = text }]
        };
}

public sealed class InlineRun
{
    public string Text { get; set; } = string.Empty;
    public TextStyle Style { get; set; } = new();
}
