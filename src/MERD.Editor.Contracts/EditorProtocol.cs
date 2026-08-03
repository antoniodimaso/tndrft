using System.Text.Json.Nodes;

namespace MERD.Editor.Contracts;

public static class EditorProtocol
{
    public const int CurrentVersion = 4;
    public const int MaxMessageCharacters = 16 * 1024 * 1024;
    public static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(5);
}

public static class EditorMessageTypes
{
    public const string Ready = "ready";
    public const string ContentChanged = "contentChanged";
    public const string Dirty = "dirty";
    public const string StatusChanged = "statusChanged";
    public const string Error = "error";
    public const string PluginMessage = "pluginMessage";

    public const string LoadDocument = "loadDocument";
    public const string Clear = "clear";
    public const string ExecuteCommand = "executeCommand";
    public const string SetZoom = "setZoom";
    public const string SetTheme = "setTheme";
    public const string Focus = "focus";
    public const string InsertContent = "insertContent";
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
