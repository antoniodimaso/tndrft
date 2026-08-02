using System.Text.Json.Nodes;

namespace MERD.Editor.Contracts;

public static class EditorProtocol
{
    public const int CurrentVersion = 3;
}

public static class EditorMessageTypes
{
    public const string Ready = "ready";
    public const string ContentChanged = "contentChanged";
    public const string Dirty = "dirty";
    public const string StatusChanged = "statusChanged";
    public const string DictionaryChanged = "dictionaryChanged";
    public const string DictionaryEntryActivated = "dictionaryEntryActivated";
    public const string Error = "error";
    public const string PluginMessage = "pluginMessage";

    public const string LoadDocument = "loadDocument";
    public const string Clear = "clear";
    public const string ExecuteCommand = "executeCommand";
    public const string SetZoom = "setZoom";
    public const string SetTheme = "setTheme";
    public const string Focus = "focus";
    public const string InsertImage = "insertImage";
    public const string InsertMath = "insertMath";
    public const string InsertInlineMath = "insertInlineMath";
    public const string InsertDrawing = "insertDrawing";
    public const string InsertDefinition = "insertDefinition";
    public const string InsertPluginBlock = "insertPluginBlock";
    public const string InsertPluginInline = "insertPluginInline";
    public const string SetDictionary = "setDictionary";
    public const string FocusDefinition = "focusDefinition";
    public const string RequestSnapshot = "requestSnapshot";
}

public sealed record EditorEnvelope(
    string Type,
    JsonNode? Payload = null,
    int Version = EditorProtocol.CurrentVersion);

public sealed record EditorStatus(
    int WordCount,
    int CharacterCount,
    bool CanUndo,
    bool CanRedo,
    bool Bold,
    bool Italic,
    bool Underline,
    bool Strike,
    string ParagraphRole,
    string? FontFamily,
    double? FontSize,
    string? Foreground,
    string? Highlight,
    string Alignment);
