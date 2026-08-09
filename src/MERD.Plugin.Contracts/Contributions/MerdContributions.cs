using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Extensibility.Contracts;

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
    Func<IServiceProvider, CancellationToken, ValueTask> ExecuteAsync,
    Func<IServiceProvider, bool>? CanExecute = null,
    int Order = 0,
    Func<IServiceProvider, bool>? IsVisible = null) : MerdContribution(Id, Order);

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

public enum MerdPanelPlacement { Left, Top, Right, Bottom, Floating, Hidden }

public sealed record MerdPanelContribution(
    string Id,
    string Title,
    MerdPanelPlacement DefaultPlacement,
    double DefaultSize,
    Func<IServiceProvider, object> CreateView,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record MerdImporterContribution(
    string Id,
    string Title,
    Func<IServiceProvider, IDocumentImporter> CreateImporter,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record MerdExporterContribution(
    string Id,
    string Title,
    string DefaultExtension,
    Func<IServiceProvider, IDocumentExporter> CreateExporter,
    int Order = 0) : MerdContribution(Id, Order);

/// <param name="Migrate">
/// Converts data directly from the supplied stored schema version to <paramref name="CurrentSchemaVersion"/>.
/// The host invokes it once and preserves the original opaque data if conversion fails.
/// </param>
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
    Func<DocumentBlock, PluginBlock?>? ProjectNativeBlock = null,
    Func<PluginBlock, DocumentBlock>? MaterializeNativeBlock = null,
    Func<PluginBlock, IMerdEditorMappingContext, JsonObject>? ToEditorNodeWithContext = null,
    Func<JsonObject, IMerdEditorMappingContext, PluginBlock>? FromEditorNodeWithContext = null) : MerdContribution(Id, Order);

/// <param name="Migrate">
/// Converts data directly from the supplied stored schema version to <paramref name="CurrentSchemaVersion"/>.
/// The host invokes it once and preserves the original opaque data if conversion fails.
/// </param>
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
    Func<InlineRun, PluginInlineContent?>? ProjectNativeContent = null,
    Func<PluginInlineContent, InlineRun>? MaterializeNativeContent = null,
    Func<PluginInlineContent, IMerdEditorMappingContext, JsonObject>? ToEditorNodeWithContext = null,
    Func<JsonObject, IMerdEditorMappingContext, PluginInlineContent>? FromEditorNodeWithContext = null) : MerdContribution(Id, Order);

public sealed record MerdJsonMigrationStep(
    int FromVersion,
    Func<JsonObject, JsonObject> Apply);

public sealed record MerdDocumentStateContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    int MinimumReadableSchemaVersion = 1,
    IReadOnlyList<MerdJsonMigrationStep>? Migrations = null,
    Func<PluginDocumentState, IReadOnlyList<string>>? ValidateState = null,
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
    Func<IServiceProvider, string, CancellationToken, ValueTask> HandleAsync,
    int Order = 0) : MerdContribution(Id, Order);

public sealed record RegisteredContribution<T>(MerdPluginMetadata Owner, T Contribution)
    where T : MerdContribution;
