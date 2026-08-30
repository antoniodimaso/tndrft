using System.Collections.Immutable;

namespace MERD.Plugin.SDK;

public static class PluginSdkContract
{
    public const int MajorVersion = 3;
}

public sealed record PluginContext(
    string PluginId,
    IPluginDocumentCapability Documents,
    IPluginEditorCapability Editor,
    IPluginAssetCapability Assets,
    IPluginInteractionCapability Interactions,
    IPluginSettingsCapability Settings,
    IPluginLogger Logger,
    IPluginClock Clock,
    CancellationToken ShutdownToken,
    IPluginPackageAssetCapability? PackageAssets = null,
    IPluginLazyDocumentCapability? LazyDocuments = null);

public interface IPluginDocumentCapability
{
    ValueTask<PluginDocumentSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default);
    ValueTask<PluginOperationResult> ExecuteAsync(
        PluginDocumentRequest request,
        CancellationToken cancellationToken = default);
    event EventHandler<PluginDocumentChangedEventArgs>? Changed;
}

public abstract record PluginDocumentRequest(int ContractVersion = 1);
public sealed record SelectPluginPageRequest(Guid PageNodeId, int ContractVersion = 1)
    : PluginDocumentRequest(ContractVersion);
public enum PluginPageOpenMode
{
    ActivateExisting,
    NewTab
}

/// <summary>Opens a page in the workspace, optionally requesting a new page tab.</summary>
public sealed record OpenPluginPageRequest(
    Guid PageNodeId,
    PluginPageOpenMode Mode = PluginPageOpenMode.NewTab,
    int ContractVersion = 1) : PluginDocumentRequest(ContractVersion);
public sealed record CreatePluginChapterRequest(
    Guid? ParentNodeId,
    string Title,
    int ContractVersion = 1) : PluginDocumentRequest(ContractVersion);
public sealed record CreatePluginPageRequest(
    Guid? ParentNodeId,
    string Title,
    int ContractVersion = 1) : PluginDocumentRequest(ContractVersion);
public sealed record RenamePluginNodeRequest(
    Guid NodeId,
    string Title,
    int ContractVersion = 1) : PluginDocumentRequest(ContractVersion);
public sealed record DeletePluginNodeRequest(
    Guid NodeId,
    int ContractVersion = 1) : PluginDocumentRequest(ContractVersion);
public sealed record MovePluginNodeRequest(
    Guid NodeId,
    Guid? TargetNodeId,
    PluginDocumentNodeMovePlacement Placement,
    int ContractVersion = 1) : PluginDocumentRequest(ContractVersion);
public enum PluginDocumentNodeMovePlacement { Before, Inside, After, Root }
public sealed record UpsertPluginStateRequest(
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    ImmutableArray<Guid> AssetIds,
    long ExpectedRevision,
    int ContractVersion = 1) : PluginDocumentRequest(ContractVersion);

public sealed record PluginDocumentSnapshot(
    Guid DocumentId,
    string Title,
    long Revision,
    Guid? CurrentPageNodeId,
    ImmutableArray<PluginDocumentNodeSnapshot> Nodes,
    ImmutableArray<PluginDocumentStateSnapshot> States,
    ImmutableArray<PluginInlineAnnotationSnapshot> InlineAnnotations = default);

/// <summary>Optional SDK 2.1 access to document metadata and one page at a time.</summary>
public interface IPluginLazyDocumentCapability
{
    ValueTask<PluginDocumentOutline> GetOutlineAsync(CancellationToken cancellationToken = default);
    ValueTask<PluginDocumentPageSnapshot?> GetPageAsync(Guid pageNodeId, CancellationToken cancellationToken = default);
}

public sealed record PluginDocumentOutline(
    Guid DocumentId,
    string Title,
    long Revision,
    Guid? CurrentPageNodeId,
    ImmutableArray<PluginDocumentOutlineNode> Nodes);

public sealed record PluginDocumentOutlineNode(
    Guid NodeId,
    string Title,
    PluginDocumentNodeKind Kind,
    Guid? PageContentId,
    ImmutableArray<PluginDocumentOutlineNode> Children);

public sealed record PluginDocumentPageSnapshot(
    Guid DocumentId,
    Guid PageNodeId,
    long Revision,
    PluginDocumentNodeSnapshot Page,
    ImmutableArray<PluginInlineAnnotationSnapshot> InlineAnnotations = default);

public static class PluginDocumentRevision
{
    public static bool IsCurrent(long resultRevision, long currentRevision)
        => resultRevision == currentRevision;

    public static void EnsureCurrent(long resultRevision, long currentRevision)
    {
        if (!IsCurrent(resultRevision, currentRevision))
            throw new InvalidOperationException(
                $"The plug-in document result belongs to revision {resultRevision}, but revision {currentRevision} is current.");
    }
}

public sealed record PluginDocumentNodeSnapshot(
    Guid NodeId,
    string Title,
    PluginDocumentNodeKind Kind,
    Guid? PageContentId,
    ImmutableArray<PluginContentSnapshot> PluginContents,
    ImmutableArray<PluginDocumentNodeSnapshot> Children);

public enum PluginDocumentNodeKind { Section, Page }

public sealed record PluginContentSnapshot(
    Guid ContentId,
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    ImmutableArray<Guid> AssetIds,
    bool Inline);

public sealed record PluginDocumentStateSnapshot(
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    ImmutableArray<Guid> AssetIds);

public sealed record PluginDocumentChangeSet(
    long PreviousRevision,
    long Revision,
    ImmutableHashSet<Guid> NodeIds,
    ImmutableHashSet<Guid> PageIds,
    ImmutableHashSet<Guid> ContentIds,
    ImmutableHashSet<Guid> AssetIds,
    ImmutableHashSet<string> PluginStateKeys,
    bool StructureChanged,
    bool AffectsEntireDocument);

public static class PluginDocumentChangeSetExtensions
{
    public static bool AffectsPage(this PluginDocumentChangeSet changes, Guid pageId)
        => changes.AffectsEntireDocument
            || changes.StructureChanged
            || changes.PageIds.Contains(pageId);

    public static bool AffectsContent(this PluginDocumentChangeSet changes, Guid contentId)
        => changes.AffectsEntireDocument
            || changes.ContentIds.Contains(contentId);

    public static bool AffectsAsset(this PluginDocumentChangeSet changes, Guid assetId)
        => changes.AffectsEntireDocument
            || changes.AssetIds.Contains(assetId);

    public static bool AffectsPluginState(this PluginDocumentChangeSet changes, string pluginId, string typeId)
        => changes.AffectsEntireDocument
            || changes.PluginStateKeys.Contains($"{pluginId}:{typeId}");

    public static bool AffectsStructure(this PluginDocumentChangeSet changes)
        => changes.AffectsEntireDocument || changes.StructureChanged;
}

public sealed class PluginDocumentChangedEventArgs(PluginDocumentChangeSet changes) : EventArgs
{
    public PluginDocumentChangeSet Changes { get; } = changes;
}

public interface IPluginEditorCapability
{
    bool IsPageSelected { get; }
    event EventHandler<PluginEditorMessageReceivedEventArgs>? MessageReceived;
    ValueTask<PluginOperationResult<PluginEditorSelectionSnapshot>> GetSelectionAsync(
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(PluginOperationResult.Failure<PluginEditorSelectionSnapshot>(
            "The host does not expose editor selection data."));
    ValueTask<PluginOperationResult> ExecuteAsync(
        PluginEditorRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class PluginEditorMessageReceivedEventArgs(
    string messageType,
    PluginPayload payload,
    int contractVersion,
    string messageId,
    Guid pageId,
    int generation) : EventArgs
{
    public string MessageType { get; } = messageType;
    public PluginPayload Payload { get; } = payload;
    public int ContractVersion { get; } = contractVersion;
    public string MessageId { get; } = messageId;
    public Guid PageId { get; } = pageId;
    public int Generation { get; } = generation;
}

public abstract record PluginEditorRequest(int ContractVersion = 1);
public enum PluginEditorInsertionPlacement { Selection, TopLevelAfterSelection }
public sealed record InsertPluginContentRequest(
    PluginPayload EditorNode,
    PluginEditorInsertionPlacement Placement = PluginEditorInsertionPlacement.Selection,
    ImmutableArray<Guid> AssetIds = default,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);
public sealed record ExecutePluginEditorActionRequest(
    string ActionId,
    PluginPayload? Argument = null,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);
public sealed record SendPluginEditorMessageRequest(
    string MessageType,
    PluginPayload Payload,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);

public sealed record RevealPluginAnnotationRequest(
    Guid PageNodeId,
    Guid AnnotationId,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);

public interface IPluginAssetCapability
{
    ValueTask<PluginAssetInfo?> FindAsync(Guid assetId, CancellationToken cancellationToken = default);
    ValueTask<Stream?> OpenReadAsync(Guid assetId, CancellationToken cancellationToken = default);
    ValueTask<PluginOperationResult<Guid>> ImportAsync(
        PluginAssetImportRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Read-only access to files shipped inside the current plugin package.</summary>
public interface IPluginPackageAssetCapability
{
    ValueTask<Stream?> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default);
    bool Exists(string relativePath);

    /// <summary>Returns package files below a validated relative directory.</summary>
    IReadOnlyList<string> EnumerateFiles(string relativeDirectory);
}

public sealed record PluginAssetImportRequest(string Path, int ContractVersion = 1);

public interface IPluginInteractionCapability
{
    ValueTask<string?> PromptAsync(PluginPromptRequest request, CancellationToken cancellationToken = default);
    ValueTask<string?> PickFileAsync(PluginFilePickerRequest request, CancellationToken cancellationToken = default);
    ValueTask ShowInfoAsync(string message, string? title = null, CancellationToken cancellationToken = default);
    ValueTask<bool> ConfirmAsync(string message, string? title = null, CancellationToken cancellationToken = default);
    ValueTask ShowPanelAsync(string panelId, CancellationToken cancellationToken = default);
    ValueTask<PluginOperationResult> OpenExternalUriAsync(
        string uri,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(PluginOperationResult.Failure(
            "The host does not expose external URI opening."));
}

public sealed record PluginPromptRequest(
    string Message,
    string InitialValue = "",
    string? Title = null,
    bool Multiline = false);
public sealed record PluginFileFilter(string Name, ImmutableArray<string> Extensions);
public sealed record PluginFilePickerRequest(
    string Title,
    ImmutableArray<PluginFileFilter> Filters);

public interface IPluginSettingsCapability
{
    ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken = default);
    ValueTask SetAsync(string key, string? value, CancellationToken cancellationToken = default);
}

public interface IPluginLogger
{
    void Debug(string message);
    void Info(string message);
    void Warn(string message);
    void LogError(Exception exception, string message);
}

public interface IPluginClock { DateTimeOffset UtcNow { get; } }

public interface IPluginLifecycle
{
    ValueTask InitializeAsync(PluginContext context, CancellationToken cancellationToken = default);
    ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

public sealed record PluginAssetInfo(Guid Id, string FileName, string MediaType, long Length, string Sha256);

public readonly record struct PluginOperationResult(bool Succeeded, string? Error, Guid? NodeId = null)
{
    public static PluginOperationResult Success(Guid? nodeId = null) => new(true, null, nodeId);
    public static PluginOperationResult Failure(string error) => new(false, error, null);
    public static PluginOperationResult<T> Success<T>(T value) => new(true, value, null);
    public static PluginOperationResult<T> Failure<T>(string error) => new(false, default, error);
}

public readonly record struct PluginOperationResult<T>(bool Succeeded, T? Value, string? Error);
