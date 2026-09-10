namespace MERD.Avalonia.Docking;

internal static class ToolbarPresentationText
{
    public const string DragHandleGlyph = "⋮⋮";
    public const string PreviousGlyph = "‹";
    public const string NextGlyph = "›";
    public const string PreviousPageAccessibleName = "Previous toolbar page";
    public const string NextPageAccessibleName = "Next toolbar page";

    public static string ReorderGroup(string title) => $"Reorder {title} group";
    public static string DragGroup(string title) => $"Drag to reorder {title}";
    public static string MoveGroupPrevious(string title) => $"Move {title} previous";
    public static string MoveGroupNext(string title) => $"Move {title} next";
}
