using MERD.Domain;
using System.Text.Json.Nodes;
using MERD.Domain.Documents;
using MERD.Application.Results;
using MERD.Extensibility.Contracts;

namespace MERD.Presentation.Abstractions;

public interface IPageEditorGateway : IMerdEditorPluginChannel
{
    event EventHandler? ContentChanged;
    event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted;
    event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    EditorSynchronizationState SynchronizationState => EditorSynchronizationState.Unknown;

    void ShowPage(PageContent page, DocumentSnapshot snapshot);
    void Clear();
    Task FlushAsync(CancellationToken cancellationToken = default);
    void CompleteSnapshotPersistence(Guid pageContentId, bool succeeded) { }
    void Focus();
    void InsertContent(
        JsonObject node,
        JsonObject? assets = null,
        MerdEditorInsertionPlacement placement = MerdEditorInsertionPlacement.Selection);
    void ExecuteCommand(string command, object? argument = null);
    void SetZoom(double zoomFactor);
}

public enum EditorSynchronizationState
{
    Unknown,
    Clean,
    Pending
}

public sealed class EditorPageSnapshotEventArgs(Guid pageContentId, PageContent content) : EventArgs
{
    public Guid PageContentId { get; } = pageContentId;
    public PageContent Content { get; } = content;
}

public sealed class EditorStatusChangedEventArgs : EventArgs
{
    public EditorStatusChangedEventArgs(
        int wordCount,
        int characterCount,
        double zoomFactor,
        bool canUndo = false,
        bool canRedo = false,
        bool? bold = false,
        bool? italic = false,
        bool? underline = false,
        bool? strike = false,
        string? paragraphRole = "normal",
        string? alignment = "left",
        string? fontFamily = null,
        double? fontSize = null,
        string? foreground = null,
        string? highlight = null,
        bool? bulletList = false,
        bool? orderedList = false)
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
        BulletList = bulletList;
        OrderedList = orderedList;
    }

    public int WordCount { get; }
    public int CharacterCount { get; }
    public double ZoomFactor { get; }
    public bool CanUndo { get; }
    public bool CanRedo { get; }
    public bool? Bold { get; }
    public bool? Italic { get; }
    public bool? Underline { get; }
    public bool? Strike { get; }
    public string? ParagraphRole { get; }
    public string? Alignment { get; }
    public string? FontFamily { get; }
    public double? FontSize { get; }
    public string? Foreground { get; }
    public string? Highlight { get; }
    public bool? BulletList { get; }
    public bool? OrderedList { get; }
}
