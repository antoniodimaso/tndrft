using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Extensibility.Contracts;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;
using MERD.ImportExport.Contracts;
using MERD.Kernel;

namespace MERD.Extensibility.Contributions;

public static class MerdMenuSlots
{
    public const string File = "file";
    public const string Edit = "edit";
    public const string Insert = "insert";
    public const string View = "view";
    public const string Plugins = "plugins";

    public static bool IsKnown(string value) => value is File or Edit or Insert or View or Plugins;
}

public static class MerdToolbarGroups
{
    public const string Insert = "insert";
}

public abstract record MerdContribution(string Id, int Order = 0)
{
    public void Validate(string kind)
    {
        if (!MerdIdentifiers.IsValid(Id))
        {
            throw new InvalidDataException($"Invalid {kind} identifier '{Id}'.");
        }
    }
}

public sealed record MerdCommandContribution(
    string Id,
    string Title,
    Func<CancellationToken, ValueTask> ExecuteAsync,
    Func<bool>? CanExecute = null,
    int Order = 0,
    Func<bool>? IsVisible = null) : MerdContribution(Id, Order);

public sealed record MerdMenuItemContribution(
    string Id,
    string MenuId,
    string Label,
    string CommandId,
    int Order = 0,
    string? Shortcut = null,
    bool BeginGroup = false) : MerdContribution(Id, Order);

public sealed record MerdToolbarItemContribution(
    string Id,
    string GroupId,
    string CommandId,
    string Tooltip,
    int Order = 0,
    string? Icon = null,
    string? Text = null,
    bool BeginGroup = false) : MerdContribution(Id, Order);

public enum MerdPanelPlacement { Left, Top, Right, Bottom, Hidden }

public sealed record MerdPanelContribution(
    string Id,
    string Title,
    MerdPanelPlacement DefaultPlacement,
    double DefaultSize,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record MerdPanelActionContribution(
    string Id,
    string PanelId,
    string Label,
    string CommandId,
    int Order = 0,
    bool BeginGroup = false) : MerdContribution(Id, Order);

public sealed record MerdImporterContribution(
    string Id,
    string Title,
    Func<IDocumentImporter> CreateImporter,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record MerdExporterContribution(
    string Id,
    string Title,
    string DefaultExtension,
    Func<IDocumentExporter> CreateExporter,
    int Order = 0) : MerdContribution(Id, Order);





public sealed record MerdDocumentBlockContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    string? EditorNodeType = null,
    Func<PluginBlock, JsonObject>? ToEditorNode = null,
    Func<JsonObject, PluginBlock>? FromEditorNode = null,
    int Order = 0,
    int MinimumReadableSchemaVersion = 1,
    Func<int, JsonObject, JsonObject>? Migrate = null,
    Func<PluginBlock, IMerdEditorMappingContext, JsonObject>? ToEditorNodeWithContext = null,
    Func<JsonObject, IMerdEditorMappingContext, PluginBlock>? FromEditorNodeWithContext = null,
    Func<PluginBlock, PluginValidationResult>? ValidateContent = null,
    Func<PluginBlock, string?>? SearchText = null) : MerdContribution(Id, Order);





public sealed record MerdInlineContentContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    string? EditorNodeType = null,
    Func<PluginInlineContent, JsonObject>? ToEditorNode = null,
    Func<JsonObject, PluginInlineContent>? FromEditorNode = null,
    int Order = 0,
    int MinimumReadableSchemaVersion = 1,
    Func<int, JsonObject, JsonObject>? Migrate = null,
    Func<PluginInlineContent, IMerdEditorMappingContext, JsonObject>? ToEditorNodeWithContext = null,
    Func<JsonObject, IMerdEditorMappingContext, PluginInlineContent>? FromEditorNodeWithContext = null,
    Func<PluginInlineContent, PluginValidationResult>? ValidateContent = null,
    Func<PluginInlineContent, string?>? SearchText = null) : MerdContribution(Id, Order);

public sealed record MerdInlineMarkContribution(
    string Id,
    string PluginId,
    string TypeId,
    int CurrentSchemaVersion,
    int MinimumReadableSchemaVersion = 1,
    Func<int, JsonObject, JsonObject>? Migrate = null,
    Func<PluginInlineMark, PluginValidationResult>? ValidateMark = null,
    int Order = 0,
    string EditorMarkType = "pluginMark") : MerdContribution(Id, Order);

public sealed record MerdMarkdownProjectionContribution(
    string Id,
    string PluginId,
    string TypeId,
    MerdMarkdownProjection Projection,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record MerdPdfProjectionContribution(
    string Id,
    string PluginId,
    string TypeId,
    MerdPdfProjection Projection,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record MerdJsonMigrationStep(
    int FromVersion,
    Func<JsonObject, JsonObject> Apply);

public sealed record MerdDocumentStateContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    int MinimumReadableSchemaVersion = 1,
    IReadOnlyList<MerdJsonMigrationStep>? Migrations = null,
    Func<PluginDocumentState, PluginValidationResult>? ValidateState = null,
    int Order = 0) : MerdContribution(Id, Order);

public interface IMerdEditorMappingContext
{
    JsonObject ToEditorNode(DocumentBlock block);
    DocumentBlock? FromEditorNode(JsonObject node);
}

public sealed record MerdEditorExtensionContribution(
    string Id,
    string ScriptPath,
    string? StylePath = null,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record MerdFileDropContribution(
    string Id,
    IReadOnlyCollection<string> Extensions,
    Func<string, CancellationToken, ValueTask> HandleAsync,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record RegisteredContribution<T>(MerdContributionOwner Owner, T Contribution)
    where T : MerdContribution;
