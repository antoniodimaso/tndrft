namespace tndrft.Domain.Blocks;

public abstract record DocumentBlock
{
    public Guid Id { get; internal init; } = Guid.NewGuid();
    public abstract BlockKind Kind { get; }
}

public enum BlockKind { Paragraph, List, HorizontalRule, Plugin }
