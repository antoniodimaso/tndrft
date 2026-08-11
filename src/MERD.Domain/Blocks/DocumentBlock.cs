using System.Text.Json.Serialization;

namespace MERD.Domain.Blocks;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(ParagraphBlock), "paragraph")]
[JsonDerivedType(typeof(ListBlock), "list")]
[JsonDerivedType(typeof(HorizontalRuleBlock), "horizontal-rule")]
[JsonDerivedType(typeof(PluginBlock), "plugin")]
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
