namespace tndrft.Plugin.SDK;

/// <summary>
/// A persisted occurrence of a plug-in inline annotation in the current document.
/// The snapshot exposes location and text, while keeping the payload opaque to tndrft.
/// </summary>
public sealed record PluginInlineAnnotationSnapshot(
    Guid AnnotationId,
    Guid PageNodeId,
    Guid PageContentId,
    Guid RunId,
    string Text,
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload);

/// <summary>Semantic selection data shared by plug-ins and the editor.</summary>
public sealed record PluginEditorSelectionSnapshot(
    Guid PageNodeId,
    string Text,
    bool IsCollapsed,
    int ContractVersion = 1);

/// <summary>Applies a new annotation to the current editor selection.</summary>
public sealed record ApplyPluginInlineMarkRequest(
    Guid AnnotationId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);

/// <summary>Inserts text and applies a new annotation to the inserted range.</summary>
public sealed record InsertPluginInlineMarkTextRequest(
    string Text,
    Guid AnnotationId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    PluginEditorInsertionPlacement Placement = PluginEditorInsertionPlacement.Selection,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);

/// <summary>Updates every occurrence of an existing annotation in the current document.</summary>
public sealed record UpdatePluginInlineMarkRequest(
    Guid AnnotationId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);

/// <summary>Removes every occurrence of an existing annotation in the current document.</summary>
public sealed record RemovePluginInlineMarkRequest(
    Guid AnnotationId,
    int ContractVersion = 1) : PluginEditorRequest(ContractVersion);
