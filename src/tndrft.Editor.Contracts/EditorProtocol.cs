using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace tndrft.Editor.Contracts;

public static class EditorProtocol
{
    public const int CurrentVersion = 8;
    public const int MaxMessageCharacters = 16 * 1024 * 1024;
    public const int MaxDocumentTransferCharacters = 16 * 1024 * 1024;
    public const int MaxAssetBytes = 64 * 1024 * 1024;
    public const int MaxPluginPayloadCharacters = 1024 * 1024;
    public const int TransferChunkCharacters = 256 * 1024;
    public const int AssetChunkBytes = 256 * 1024;
    public static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(30);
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
    public const string BeginDocumentTransfer = "beginDocumentTransfer";
    public const string AppendDocumentChunk = "appendDocumentChunk";
    public const string CommitDocumentTransfer = "commitDocumentTransfer";
    public const string BeginAssetTransfer = "beginAssetTransfer";
    public const string AppendAssetChunk = "appendAssetChunk";
    public const string CommitAssetTransfer = "commitAssetTransfer";
    public const string BeginSnapshotTransfer = "beginSnapshotTransfer";
    public const string AppendSnapshotChunk = "appendSnapshotChunk";
    public const string CommitSnapshotTransfer = "commitSnapshotTransfer";
    public const string ApplyIncrementalUpdate = "applyIncrementalUpdate";
    public const string IncrementalUpdateApplied = "incrementalUpdateApplied";
    public const string Acknowledged = "acknowledged";
    public const string PrintPageReady = "printPageReady";
}

public sealed record EditorEnvelope(
    string Type,
    JsonNode? Payload = null,
    int Version = EditorProtocol.CurrentVersion,
    string? MessageId = null);

public sealed partial record EditorCommandPayload(string Command, JsonNode? Argument = null)
{
    public JsonObject ToJson()
    {
        if (!CommandName().IsMatch(Command))
        {
            throw new InvalidDataException("The editor command identifier is invalid.");
        }
        return new JsonObject
        {
            ["command"] = Command,
            ["argument"] = Argument?.DeepClone()
        };
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex CommandName();
}

public sealed record EditorStatus(
    int WordCount,
    int CharacterCount,
    bool CanUndo,
    bool CanRedo,
    bool? Bold,
    bool? Italic,
    bool? Underline,
    bool? Strike,
    string? ParagraphRole,
    string? FontFamily,
    double? FontSize,
    string? Foreground,
    string? Highlight,
    string? Alignment,
    bool? BulletList = false,
    bool? OrderedList = false,
    string[]? MixedFormatting = null);

public sealed record EditorIncrementalUpdatePayload(
    Guid PageId,
    long Revision,
    Guid BlockId,
    JsonObject? Block,
    bool Remove = false)
{
    public JsonObject ToJson()
    {
        if (PageId == Guid.Empty || BlockId == Guid.Empty || Revision < 0)
        {
            throw new InvalidDataException("The editor incremental update identifiers are invalid.");
        }
        if (!Remove && Block is null)
        {
            throw new InvalidDataException("An incremental update must contain a block unless it removes one.");
        }
        return new JsonObject
        {
            ["pageId"] = PageId.ToString("D"),
            ["revision"] = Revision,
            ["blockId"] = BlockId.ToString("D"),
            ["block"] = Block?.DeepClone(),
            ["remove"] = Remove
        };
    }
}
