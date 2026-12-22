using tndrft.Domain.Styling;

namespace tndrft.Presentation.Abstractions;

public abstract record EditorCommand
{
    private EditorCommand() { }

    public sealed record Perform(EditorAction Action) : EditorCommand;
    public sealed record SetFontFamily(string Family) : EditorCommand;
    public sealed record SetFontSize(double Points) : EditorCommand;
    public sealed record SetParagraphRole(ParagraphRole Role) : EditorCommand;
    public sealed record SetTextColor(string Color) : EditorCommand;
    public sealed record SetHighlight(string? Color) : EditorCommand;
}

public enum EditorAction
{
    Undo,
    Redo,
    Cut,
    Copy,
    Paste,
    SelectAll,
    ToggleBold,
    ToggleItalic,
    ToggleUnderline,
    ToggleStrikethrough,
    AlignLeft,
    AlignCenter,
    AlignRight,
    ToggleBulletList,
    ToggleOrderedList
}
