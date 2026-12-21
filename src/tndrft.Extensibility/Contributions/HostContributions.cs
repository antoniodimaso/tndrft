using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Extensibility.Contracts;
using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;
using tndrft.ImportExport.Contracts;
using tndrft.Kernel;

namespace tndrft.Extensibility.Contributions;

public static class HostMenuSlots
{
    public const string File = "file";
    public const string Edit = "edit";
    public const string Insert = "insert";
    public const string View = "view";
    public const string Plugins = "plugins";

    public static bool IsKnown(string value) => value is File or Edit or Insert or View or Plugins;
}

public abstract record HostContribution(string Id, int Order = 0)
{
    public void Validate(string kind)
    {
        if (!ExternalIdentifierPolicy.IsValid(Id))
        {
            throw new InvalidDataException($"Invalid {kind} identifier '{Id}'.");
        }
    }
}

public sealed record HostCommandContribution(
    string Id,
    string Title,
    Func<CancellationToken, ValueTask> ExecuteAsync,
    Func<bool>? CanExecute = null,
    int Order = 0,
    Func<bool>? IsVisible = null) : HostContribution(Id, Order);

public sealed record HostMenuItemContribution(
    string Id,
    string MenuId,
    string Label,
    string CommandId,
    int Order = 0,
    string? Shortcut = null,
    bool BeginGroup = false) : HostContribution(Id, Order);

public enum HostToolbarButtonLayout
{
    Compact,
    Large,
    Wide
}

public sealed record HostToolbarButtonContribution(
    string Id,
    string CommandId,
    string Tooltip,
    int Order = 0,
    string? Icon = null,
    string? Text = null) : HostContribution(Id, Order)
{
    public HostToolbarButtonLayout Layout { get; init; } = HostToolbarButtonLayout.Compact;
}

public sealed record HostToolbarGroupContribution(
    string Id,
    string Title,
    IReadOnlyList<HostToolbarButtonContribution> Buttons) : HostContribution(Id);

public enum HostPanelPlacement { Left, Top, Right, Bottom, Hidden }

public sealed record HostPanelContribution(
    string Id,
    string Title,
    HostPanelPlacement DefaultPlacement,
    double DefaultSize,
    int Order = 0) : HostContribution(Id, Order);

public sealed record HostPanelActionContribution(
    string Id,
    string PanelId,
    string Label,
    string CommandId,
    int Order = 0,
    bool BeginGroup = false) : HostContribution(Id, Order);

public sealed record HostImporterContribution(
    string Id,
    string Title,
    Func<IDocumentImporter> CreateImporter,
    int Order = 0) : HostContribution(Id, Order);

public sealed record HostExporterContribution(
    string Id,
    string Title,
    string DefaultExtension,
    Func<IDocumentExporter> CreateExporter,
    int Order = 0) : HostContribution(Id, Order);





public sealed record ProjectDocumentBlockContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    string? EditorNodeType = null,
    Func<PluginBlock, JsonObject>? ToEditorNode = null,
    Func<JsonObject, PluginBlock>? FromEditorNode = null,
    int Order = 0,
    int MinimumReadableSchemaVersion = 1,
    Func<int, JsonObject, JsonObject>? Migrate = null,
    Func<PluginBlock, IEditorMappingContext, JsonObject>? ToEditorNodeWithContext = null,
    Func<JsonObject, IEditorMappingContext, PluginBlock>? FromEditorNodeWithContext = null,
    Func<PluginBlock, PluginValidationResult>? ValidateContent = null,
    Func<PluginBlock, string?>? SearchText = null) : HostContribution(Id, Order);





public sealed record HostInlineContentContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    string? EditorNodeType = null,
    Func<PluginInlineContent, JsonObject>? ToEditorNode = null,
    Func<JsonObject, PluginInlineContent>? FromEditorNode = null,
    int Order = 0,
    int MinimumReadableSchemaVersion = 1,
    Func<int, JsonObject, JsonObject>? Migrate = null,
    Func<PluginInlineContent, IEditorMappingContext, JsonObject>? ToEditorNodeWithContext = null,
    Func<JsonObject, IEditorMappingContext, PluginInlineContent>? FromEditorNodeWithContext = null,
    Func<PluginInlineContent, PluginValidationResult>? ValidateContent = null,
    Func<PluginInlineContent, string?>? SearchText = null) : HostContribution(Id, Order);

public sealed record HostInlineMarkContribution(
    string Id,
    string PluginId,
    string TypeId,
    int CurrentSchemaVersion,
    int MinimumReadableSchemaVersion = 1,
    Func<int, JsonObject, JsonObject>? Migrate = null,
    Func<PluginInlineMark, PluginValidationResult>? ValidateMark = null,
    int Order = 0,
    string EditorMarkType = "pluginMark") : HostContribution(Id, Order);

public sealed record MarkdownProjectionContribution(
    string Id,
    string PluginId,
    string TypeId,
    MarkdownProjection Projection,
    int Order = 0) : HostContribution(Id, Order);

public sealed record PdfProjectionContribution(
    string Id,
    string PluginId,
    string TypeId,
    PdfProjection Projection,
    int Order = 0) : HostContribution(Id, Order);

public sealed record HostJsonMigrationStep(
    int FromVersion,
    Func<JsonObject, JsonObject> Apply);

public sealed record ProjectDocumentStateContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    int MinimumReadableSchemaVersion = 1,
    IReadOnlyList<HostJsonMigrationStep>? Migrations = null,
    Func<PluginDocumentState, PluginValidationResult>? ValidateState = null,
    int Order = 0) : HostContribution(Id, Order);

public interface IEditorMappingContext
{
    JsonObject ToEditorNode(DocumentBlock block);
    DocumentBlock? FromEditorNode(JsonObject node);
}

public sealed record HostEditorExtensionContribution(
    string Id,
    string ScriptPath,
    string? StylePath = null,
    int Order = 0) : HostContribution(Id, Order);

public sealed record HostFileDropContribution(
    string Id,
    IReadOnlyCollection<string> Extensions,
    Func<string, CancellationToken, ValueTask> HandleAsync,
    int Order = 0) : HostContribution(Id, Order);

public sealed record HostAppearanceContribution(
    string Id,
    string Title,
    PluginAppearanceSurfaceKind SurfaceKind,
    string TargetId,
    IReadOnlyList<PluginThemeColorSlot> Colors,
    int Order = 0) : HostContribution(Id, Order);

public sealed record RegisteredContribution<T>(ContributionOwner Owner, T Contribution)
    where T : HostContribution;
