using MERD.Domain.Styling;

namespace MERD.Domain.Blocks;

public sealed class ListBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.List;
    public bool Ordered { get; set; }
    public int StartIndex { get; set; } = 1;
    public List<ListItemContent> Items { get; set; } = [];
}

public sealed class ListItemContent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public List<InlineRun> Runs { get; set; } = [new InlineRun()];
    public ParagraphStyle Style { get; set; } = new();
}
