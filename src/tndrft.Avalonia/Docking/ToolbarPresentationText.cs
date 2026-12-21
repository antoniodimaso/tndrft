namespace tndrft.Avalonia.Docking;

internal static class ToolbarPresentationText
{
    public const string OptionsGlyph = "⋯";
    public const string PreviousGlyph = "‹";
    public const string NextGlyph = "›";
    public const string MovePreviousLabel = "Move previous";
    public const string MoveNextLabel = "Move next";
    public const string PreviousPageAccessibleName = "Previous toolbar page";
    public const string NextPageAccessibleName = "Next toolbar page";

    public static string ReorderGroup(string title) => $"Reorder {title} group";
    public static string DragGroup(string title) => $"Drag to reorder {title}";
    public static string GroupOptions(string title) => $"{title} group options";
}
