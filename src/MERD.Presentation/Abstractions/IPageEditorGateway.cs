using MERD.Domain;
using MERD.Domain.Blocks;
using System.Text.Json.Nodes;
using MERD.Domain.Documents;

namespace MERD.Presentation.Abstractions;

public interface IPageEditorGateway
{
    bool IsAttached { get; }
    event EventHandler? ContentChanged;
    event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    event EventHandler<EditorDefinitionsChangedEventArgs>? DefinitionsChanged;
    event EventHandler<EditorDictionaryEntryActivatedEventArgs>? DictionaryEntryActivated;
    event EventHandler<EditorPluginMessageEventArgs>? PluginMessageReceived;

    void ShowPage(PageContent page, MerdProject project);
    void Clear();
    Task FlushAsync(CancellationToken cancellationToken = default);
    void Focus();
    void InsertImage(ImageBlock image);
    void InsertMath(MathBlock math);
    void InsertInlineMath(string latex);
    void InsertDrawing(DrawingBlock drawing);
    void InsertDefinition(DefinitionBlock definition);
    void InsertPluginBlock(PluginBlock block);
    void InsertPluginInline(PluginInlineContent content);
    void SetDictionaryEntries(IReadOnlyList<EditorDictionaryEntry> entries);
    void FocusDefinition(Guid blockId);
    void ExecuteCommand(string command, object? argument = null);
    void SetZoom(double zoomFactor);
    void SendPluginMessage(string pluginId, string messageType, JsonNode? payload = null);
}

public sealed class EditorStatusChangedEventArgs : EventArgs
{
    public EditorStatusChangedEventArgs(
        int wordCount,
        int characterCount,
        double zoomFactor,
        bool canUndo = false,
        bool canRedo = false,
        bool bold = false,
        bool italic = false,
        bool underline = false,
        bool strike = false,
        string paragraphRole = "normal",
        string alignment = "left",
        string? fontFamily = null,
        double? fontSize = null,
        string? foreground = null,
        string? highlight = null)
    {
        WordCount = wordCount;
        CharacterCount = characterCount;
        ZoomFactor = zoomFactor;
        CanUndo = canUndo;
        CanRedo = canRedo;
        Bold = bold;
        Italic = italic;
        Underline = underline;
        Strike = strike;
        ParagraphRole = paragraphRole;
        Alignment = alignment;
        FontFamily = fontFamily;
        FontSize = fontSize;
        Foreground = foreground;
        Highlight = highlight;
    }

    public int WordCount { get; }
    public int CharacterCount { get; }
    public double ZoomFactor { get; }
    public bool CanUndo { get; }
    public bool CanRedo { get; }
    public bool Bold { get; }
    public bool Italic { get; }
    public bool Underline { get; }
    public bool Strike { get; }
    public string ParagraphRole { get; }
    public string Alignment { get; }
    public string? FontFamily { get; }
    public double? FontSize { get; }
    public string? Foreground { get; }
    public string? Highlight { get; }
}


public sealed record EditorDefinitionSnapshot(Guid BlockId, string Term, string Content);

public sealed class EditorDefinitionsChangedEventArgs(
    Guid pageId,
    IReadOnlyList<EditorDefinitionSnapshot> definitions) : EventArgs
{
    public Guid PageId { get; } = pageId;
    public IReadOnlyList<EditorDefinitionSnapshot> Definitions { get; } = definitions;
}

public sealed record EditorDictionaryEntry(Guid BlockId, string Term);

public sealed class EditorDictionaryEntryActivatedEventArgs(Guid blockId) : EventArgs
{
    public Guid BlockId { get; } = blockId;
}

public sealed class EditorPluginMessageEventArgs(string pluginId, string messageType, JsonNode? payload) : EventArgs
{
    public string PluginId { get; } = pluginId;
    public string MessageType { get; } = messageType;
    public JsonNode? Payload { get; } = payload;
}
