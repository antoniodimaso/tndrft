using System.Collections.Immutable;
using tndrft.Domain.Styling;

namespace tndrft.Domain.Blocks;

public sealed record ListBlock : DocumentBlock
{
    internal ListBlock() { }

    public override BlockKind Kind => BlockKind.List;
    public bool Ordered { get; internal init; }
    public int StartIndex { get; internal init; } = 1;
    public ImmutableArray<ListItemContent> Items { get; internal init; } = [];

    public static ListBlock Create(
        Guid id,
        bool ordered,
        int startIndex,
        IEnumerable<ListItemContent> items)
    {
        if (id == Guid.Empty) throw new ArgumentException("The block identifier cannot be empty.", nameof(id));
        ArgumentOutOfRangeException.ThrowIfLessThan(startIndex, 1);
        ArgumentNullException.ThrowIfNull(items);
        return new ListBlock { Id = id, Ordered = ordered, StartIndex = startIndex, Items = items.ToImmutableArray() };
    }

    public static ListBlock Create(bool ordered, int startIndex, IEnumerable<ListItemContent> items)
        => Create(Guid.NewGuid(), ordered, startIndex, items);

    public ListBlock WithItems(IEnumerable<ListItemContent> items)
        => this with { Items = items.ToImmutableArray() };
}

public sealed record ListItemContent
{
    internal ListItemContent() { }

    public Guid Id { get; internal init; } = Guid.NewGuid();
    public ImmutableArray<InlineRun> Runs { get; internal init; } = [new InlineRun()];
    public ParagraphStyle Style { get; internal init; } = new();

    public static ListItemContent Create(
        Guid id,
        ParagraphStyle style,
        IEnumerable<InlineRun> runs)
    {
        if (id == Guid.Empty) throw new ArgumentException("The list item identifier cannot be empty.", nameof(id));
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(runs);
        return new ListItemContent { Id = id, Style = style, Runs = runs.ToImmutableArray() };
    }

    public static ListItemContent Create(ParagraphStyle style, IEnumerable<InlineRun> runs)
        => Create(Guid.NewGuid(), style, runs);

    public ListItemContent WithRuns(IEnumerable<InlineRun> runs)
        => this with { Runs = runs.ToImmutableArray() };
}
