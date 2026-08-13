using System.Collections.Immutable;
using MERD.Domain.Styling;

namespace MERD.Domain.Blocks;

public sealed record ListBlock : DocumentBlock
{
    internal ListBlock() { }

    public override BlockKind Kind => BlockKind.List;
    public bool Ordered { get; internal init; }
    public int StartIndex { get; internal init; } = 1;
    public ImmutableArray<ListItemContent> Items { get; internal init; } = [];
}

public sealed record ListItemContent
{
    internal ListItemContent() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public ImmutableArray<InlineRun> Runs { get; internal init; } = [new InlineRun()];
    public ParagraphStyle Style { get; internal init; } = new();
}
