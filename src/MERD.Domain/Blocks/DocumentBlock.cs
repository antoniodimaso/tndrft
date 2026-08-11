namespace MERD.Domain.Blocks;

public abstract class DocumentBlock
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public abstract BlockKind Kind { get; }
}

public enum BlockKind
{
    Paragraph,
    List,
    HorizontalRule,
    Plugin
}
