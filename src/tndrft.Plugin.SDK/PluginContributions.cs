using System.Collections.Immutable;
using tndrft.ImportExport.Contracts;

namespace tndrft.Plugin.SDK;

public interface IPluginContributionProvider
{
    void RegisterContributions(IPluginContributionRegistry registry);
}

public interface IPluginContributionRegistry
{
    void AddCommand(PluginCommandContribution contribution);
    void AddMenuItem(PluginMenuItemContribution contribution);
    void AddToolbarGroup(PluginToolbarGroupContribution contribution);
    void AddPanel(PluginPanelContribution contribution);
    void AddPanelAction(PluginPanelActionContribution contribution);
    void AddImporter(PluginImporterContribution contribution);
    void AddExporter(PluginExporterContribution contribution);
    void AddMarkdownProjection(PluginMarkdownProjectionContribution contribution);
    void AddPdfProjection(PluginPdfProjectionContribution contribution);
    void AddBlock(PluginContentContribution contribution);
    void AddInline(PluginContentContribution contribution);
    void AddInlineMark(PluginInlineMarkContribution contribution);
    void AddDocumentState(PluginStateContribution contribution);
    void AddEditorExtension(PluginEditorExtensionContribution contribution);
    void AddFileDropHandler(PluginFileDropContribution contribution);
    void AddAppearance(PluginAppearanceContribution contribution);
}

public abstract record PluginContribution(string Id, int Order = 0);

public sealed record PluginCommandContribution(
    string Id,
    string Title,
    Func<PluginContext, CancellationToken, ValueTask> ExecuteAsync,
    Func<PluginContext, bool>? CanExecute = null,
    int Order = 0) : PluginContribution(Id, Order);

public enum PluginMenuSlot { File, Edit, Insert, View, Plugins }
public sealed record PluginMenuItemContribution(
    string Id,
    PluginMenuSlot Menu,
    string Label,
    string CommandId,
    int Order = 0,
    string? Shortcut = null,
    bool BeginGroup = false) : PluginContribution(Id, Order);

public enum PluginToolbarButtonLayout
{
    Compact,
    Large,
    Wide
}

public sealed record PluginToolbarButtonContribution(
    string Id,
    string CommandId,
    string Tooltip,
    int Order = 0,
    string? Icon = null,
    string? Text = null) : PluginContribution(Id, Order)
{
    public PluginToolbarButtonLayout Layout { get; init; } = PluginToolbarButtonLayout.Compact;
}

public sealed record PluginToolbarGroupContribution(
    string Id,
    string Title,
    ImmutableArray<PluginToolbarButtonContribution> Buttons) : PluginContribution(Id);

public enum PluginPanelPlacement { Left, Top, Right, Bottom, Hidden }
public sealed record PluginPanelContribution(
    string Id,
    string Title,
    PluginPanelPlacement DefaultPlacement,
    double DefaultSize,
    int Order = 0) : PluginContribution(Id, Order);

public sealed record PluginPanelActionContribution(
    string Id,
    string PanelId,
    string Label,
    string CommandId,
    int Order = 0,
    bool BeginGroup = false) : PluginContribution(Id, Order);

public sealed record PluginImporterContribution(
    string Id,
    string Title,
    Func<IDocumentFormatImporter> CreateImporter,
    int Order = 0) : PluginContribution(Id, Order);

public sealed record PluginExporterContribution(
    string Id,
    string Title,
    string DefaultExtension,
    Func<IDocumentFormatExporter> CreateExporter,
    int Order = 0) : PluginContribution(Id, Order);

public sealed record PluginMarkdownProjectionContribution(
    string Id,
    string TypeId,
    Func<PluginContentValue, string?>? RenderBlock = null,
    Func<PluginContentValue, string?>? RenderInline = null,
    Func<string, PluginContentValue?>? ParseBlock = null,
    Func<string, PluginContentValue?>? ParseInline = null,
    int Order = 0,
    Func<PluginInlineMarkValue, string, string?>? RenderMark = null) : PluginContribution(Id, Order);

public sealed record PluginPdfProjectionContribution(
    string Id,
    string TypeId,
    Func<PluginContentValue, PdfRenderFragment?>? RenderBlock = null,
    Func<PluginContentValue, PdfRenderFragment?>? RenderInline = null,
    int Order = 0,
    Func<PluginInlineMarkValue, string, PdfRenderFragment?>? RenderMark = null) : PluginContribution(Id, Order);

public sealed record PluginInlineMarkValue(
    Guid Id,
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload);

public sealed record PluginRecoveryPresentation(string? Label = null, string? PlainText = null);

public sealed record PluginContentValue(
    Guid Id,
    PluginPayload Data,
    ImmutableArray<Guid> AssetIds,
    PluginRecoveryPresentation? RecoveryRepresentation = null,
    PluginPayload? ExtensionData = null);

public readonly record struct PluginValidationResult
{
    private PluginValidationResult(ImmutableArray<string> issues) => Issues = issues;

    public static PluginValidationResult Valid { get; } = new([]);
    public ImmutableArray<string> Issues { get; }
    public bool IsValid => Issues.IsDefaultOrEmpty;

    public static PluginValidationResult Invalid(params string[] issues)
        => Invalid((IEnumerable<string>)issues);

    public static PluginValidationResult Invalid(IEnumerable<string> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        var materialized = issues
            .Select(issue => issue?.Trim())
            .Where(issue => !string.IsNullOrWhiteSpace(issue))
            .Select(issue => issue!)
            .Distinct(StringComparer.Ordinal)
            .ToImmutableArray();
        if (materialized.IsDefaultOrEmpty)
            throw new ArgumentException("An invalid result must contain at least one issue.", nameof(issues));
        return new PluginValidationResult(materialized);
    }
}

public delegate PluginValidationResult PluginContentValidator(PluginContentValue content);
public delegate PluginValidationResult PluginStateValidator(PluginStateValue state);

public sealed record PluginContentContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    string EditorNodeType,
    Func<PluginContentValue, PluginPayload> ToEditorNode,
    Func<PluginPayload, PluginContentValue> FromEditorNode,
    int Order = 0,
    int MinimumReadableSchemaVersion = 1,
    ImmutableArray<PluginMigrationStep> Migrations = default,
    PluginContentValidator? Validate = null,
    Func<PluginContentValue, string?>? SearchText = null) : PluginContribution(Id, Order);

public sealed record PluginMigrationStep(int FromVersion, Func<PluginPayload, PluginPayload> Apply);

public sealed record PluginInlineMarkContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    int Order = 0,
    int MinimumReadableSchemaVersion = 1,
    ImmutableArray<PluginMigrationStep> Migrations = default,
    PluginContentValidator? Validate = null,
    string EditorMarkType = "pluginMark") : PluginContribution(Id, Order);

public sealed record PluginStateContribution(
    string Id,
    string TypeId,
    int CurrentSchemaVersion,
    int MinimumReadableSchemaVersion = 1,
    ImmutableArray<PluginMigrationStep> Migrations = default,
    PluginStateValidator? Validate = null,
    int Order = 0) : PluginContribution(Id, Order);

public sealed record PluginStateValue(PluginPayload Payload, ImmutableArray<Guid> AssetIds);

public sealed record PluginEditorExtensionContribution(
    string Id,
    string ScriptPath,
    string? StylePath = null,
    int Order = 0) : PluginContribution(Id, Order);

public sealed record PluginFileDropContribution(
    string Id,
    ImmutableArray<string> Extensions,
    Func<PluginContext, string, CancellationToken, ValueTask> HandleAsync,
    int Order = 0) : PluginContribution(Id, Order);

public enum PluginAppearanceSurfaceKind
{
    Panel,
    Editor
}

public enum PluginThemeRole
{
    Background,
    Text,
    MutedText,
    Surface,
    Input,
    ControlOutline,
    Divider,
    Accent,
    AccentText,
    Error
}

public static class PluginThemeSlots
{
    public const string Background = "background";
    public const string Text = "text";
    public const string MutedText = "muted-text";
    public const string Surface = "surface";
    public const string Input = "input";
    public const string ControlOutline = "control-outline";
    public const string Divider = "divider";
    public const string Accent = "accent";
    public const string AccentText = "accent-text";
    public const string Error = "error";
}

public sealed record PluginThemePalette(
    string PluginId,
    string SurfaceId,
    IReadOnlyDictionary<string, string> Colors);

public sealed record PluginThemeColorSlot(
    string Id,
    string Label,
    string Group,
    PluginThemeRole DefaultRole,
    string? DefaultColor = null,
    int Order = 0);

public sealed record PluginAppearanceContribution(
    string Id,
    string Title,
    PluginAppearanceSurfaceKind SurfaceKind,
    string TargetId,
    ImmutableArray<PluginThemeColorSlot> Colors,
    int Order = 0) : PluginContribution(Id, Order);
