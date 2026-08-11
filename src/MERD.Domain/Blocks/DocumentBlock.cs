namespace MERD.Domain.Blocks;

public abstract record DocumentBlock
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public abstract BlockKind Kind { get; }
}

public enum BlockKind { Paragraph, List, HorizontalRule, Plugin }
