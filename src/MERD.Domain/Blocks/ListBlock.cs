using System.Collections.Immutable;
using MERD.Domain.Styling;

namespace MERD.Domain.Blocks;

public sealed record ListBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.List;
    public bool Ordered { get; init; }
    public int StartIndex { get; init; } = 1;
    public ImmutableArray<ListItemContent> Items { get; init; } = [];
}

public sealed record ListItemContent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public ImmutableArray<InlineRun> Runs { get; init; } = [new InlineRun()];
    public ParagraphStyle Style { get; init; } = new();
}
