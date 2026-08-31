using System.Text.Json;
using System.Collections.Immutable;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;

namespace MERD.Infrastructure.Storage;

internal static class PersistenceProjectV10Mapper
{
    public static ProjectDocument ToDomain(PersistenceProjectV10 source)
        => ProjectDocument.Rehydrate(
            source.Id,
            source.Title,
            source.CreatedUtc,
            source.ModifiedUtc,
            DocumentSettings.Create(
                source.Settings.DefaultFontFamily,
                source.Settings.DefaultFontSizePt,
                source.Settings.SpellCheckEnabled,
                source.Settings.CreateBackupOnSave,
                ToPayload(source.Settings.ExtensionData)),
            source.PluginStates.Select(ToDomain),
            source.PluginQuarantine.Select(ToDomain),
            source.LastActivePageNodeId,
            source.Nodes.Select(ToDomain),
            ToPayload(source.ExtensionData));

    public static PersistenceProjectV10 FromDomain(ProjectDocument source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        CreatedUtc = source.CreatedUtc,
        ModifiedUtc = source.ModifiedUtc,
        Settings = new PersistenceDocumentSettingsV10
        {
            DefaultFontFamily = source.Settings.DefaultFontFamily,
            DefaultFontSizePt = source.Settings.DefaultFontSizePt,
            SpellCheckEnabled = source.Settings.SpellCheckEnabled,
            CreateBackupOnSave = source.Settings.CreateBackupOnSave,
            ExtensionData = ToExtensionData(source.Settings.ExtensionData)
        },
        PluginStates = source.PluginStates.Select(FromDomain).ToList(),
        PluginQuarantine = source.PluginQuarantine.Select(FromDomain).ToList(),
        LastActivePageNodeId = source.LastActivePageNodeId,
        Nodes = source.Nodes.Select(FromDomain).ToList(),
        ExtensionData = ToExtensionData(source.ExtensionData)
    };

    internal static DocumentNode ToDomain(PersistenceNodeV10 source)
        => DocumentNode.Rehydrate(
            source.Id,
            source.Kind,
            source.Title,
            source.Children.Select(ToDomain),
            source.Page is null ? null : ToDomain(source.Page),
            ToPayload(source.ExtensionData));

    internal static PersistenceNodeV10 FromDomain(DocumentNode source) => new()
    {
        Id = source.Id,
        Kind = source.Kind,
        Title = source.Title,
        Children = source.Children.Select(FromDomain).ToList(),
        Page = source.Page is null ? null : FromDomain(source.Page),
        ExtensionData = ToExtensionData(source.ExtensionData)
    };

    internal static PageContent ToDomain(PersistencePageV10 source)
        => PageContent.Rehydrate(
            source.Id,
            PageSettings.Create(
                source.Settings.WidthMm,
                source.Settings.HeightMm,
                source.Settings.MarginTopMm,
                source.Settings.MarginRightMm,
                source.Settings.MarginBottomMm,
                source.Settings.MarginLeftMm,
                source.Settings.BackgroundHex,
                ToPayload(source.Settings.ExtensionData)),
            source.Blocks.Select(ToDomain),
            ToPayload(source.ExtensionData));

    internal static PersistencePageV10 FromDomain(PageContent source) => new()
    {
        Id = source.Id,
        Settings = new PersistencePageSettingsV10
        {
            WidthMm = source.Settings.WidthMm, HeightMm = source.Settings.HeightMm,
            MarginTopMm = source.Settings.MarginTopMm, MarginRightMm = source.Settings.MarginRightMm,
            MarginBottomMm = source.Settings.MarginBottomMm, MarginLeftMm = source.Settings.MarginLeftMm,
            BackgroundHex = source.Settings.BackgroundHex, ExtensionData = ToExtensionData(source.Settings.ExtensionData)
        },
        Blocks = source.Blocks.Select(FromDomain).ToList(),
        ExtensionData = ToExtensionData(source.ExtensionData)
    };

    private static DocumentBlock ToDomain(PersistenceBlockV10 source) => source switch
    {
        PersistenceParagraphV10 value => ParagraphBlock.Create(
            value.Id, value.Role, ToDomain(value.Style), value.Runs.Select(ToDomain)),
        PersistenceListV10 value => ListBlock.Create(
            value.Id,
            value.Ordered,
            value.StartIndex,
            value.Items.Select(item => ListItemContent.Create(
                item.Id, ToDomain(item.Style), item.Runs.Select(ToDomain)))),
        PersistenceRuleV10 value => HorizontalRuleBlock.Create(value.Id, value.ThicknessPt, value.ColorHex),
        PersistencePluginBlockV10 value => PluginBlock.Create(
            value.Id,
            value.PluginId,
            value.TypeId,
            value.SchemaVersion,
            PluginPayload.FromJsonObject(value.Data),
            value.AssetIds,
            ToDomain(value.Fallback),
            ToPayload(value.ExtensionData)),
        _ => throw new InvalidDataException($"Unsupported persistence block '{source.GetType().Name}'.")
    };

    private static PersistenceBlockV10 FromDomain(DocumentBlock source) => source switch
    {
        ParagraphBlock value => new PersistenceParagraphV10 { Id = value.Id, Role = value.Role, Style = FromDomain(value.Style), Runs = value.Runs.Select(FromDomain).ToList() },
        ListBlock value => new PersistenceListV10
        {
            Id = value.Id, Ordered = value.Ordered, StartIndex = value.StartIndex,
            Items = value.Items.Select(item => new PersistenceListItemV10 { Id = item.Id, Style = FromDomain(item.Style), Runs = item.Runs.Select(FromDomain).ToList() }).ToList()
        },
        HorizontalRuleBlock value => new PersistenceRuleV10 { Id = value.Id, ThicknessPt = value.ThicknessPt, ColorHex = value.ColorHex },
        PluginBlock value => new PersistencePluginBlockV10
        {
            Id = value.Id, PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion,
            Data = value.Data.ToJsonObject(), AssetIds = value.AssetIds.ToList(),
            Fallback = FromDomain(value.RecoveryRepresentation), ExtensionData = ToExtensionData(value.ExtensionData)
        },
        _ => throw new InvalidDataException($"Unsupported Domain block '{source.GetType().Name}'.")
    };

    private static InlineRun ToDomain(PersistenceRunV10 source)
        => InlineRun.Create(
            source.Id,
            source.Text,
            ToDomain(source.Style),
            source.PluginContent is null
                ? null
                : PluginInlineContent.Create(
                    source.PluginContent.PluginId,
                    source.PluginContent.TypeId,
                    source.PluginContent.SchemaVersion,
                    PluginPayload.FromJsonObject(source.PluginContent.Data),
                    source.PluginContent.AssetIds,
                    ToDomain(source.PluginContent.Fallback),
                    ToPayload(source.PluginContent.ExtensionData)),
            source.Marks.Select(mark => MERD.Kernel.PluginInlineMark.Create(
                mark.Id,
                mark.PluginId,
                mark.TypeId,
                mark.SchemaVersion,
                PluginPayload.FromJsonObject(mark.Data))));

    private static PersistenceRunV10 FromDomain(InlineRun source) => new()
    {
        Id = source.Id, Text = source.Text, Style = FromDomain(source.Style),
        Marks = source.Marks.Select(mark => new PersistenceInlineMarkV10
        {
            Id = mark.Id,
            PluginId = mark.PluginId,
            TypeId = mark.TypeId,
            SchemaVersion = mark.SchemaVersion,
            Data = mark.Payload.ToJsonObject()
        }).ToList(),
        PluginContent = source.PluginContent is null ? null : new PersistencePluginInlineV10
        {
            PluginId = source.PluginContent.PluginId, TypeId = source.PluginContent.TypeId,
            SchemaVersion = source.PluginContent.SchemaVersion, Data = source.PluginContent.Data.ToJsonObject(),
        AssetIds = source.PluginContent.AssetIds.ToList(), Fallback = FromDomain(source.PluginContent.RecoveryRepresentation),
            ExtensionData = ToExtensionData(source.PluginContent.ExtensionData)
        }
    };

    private static TextStyle ToDomain(PersistenceTextStyleV10 value)
        => TextStyle.Create(
            value.FontFamily, value.FontSizePt, value.ForegroundHex, value.HighlightHex,
            value.Bold, value.Italic, value.Underline, value.Strikethrough, value.Code,
            value.Superscript, value.Subscript);

    private static PersistenceTextStyleV10 FromDomain(TextStyle value) => new()
    {
        FontFamily = value.FontFamily, FontSizePt = value.FontSizePt, ForegroundHex = value.ForegroundHex,
        HighlightHex = value.HighlightHex, Bold = value.Bold, Italic = value.Italic, Underline = value.Underline,
        Strikethrough = value.Strikethrough, Code = value.Code, Superscript = value.Superscript, Subscript = value.Subscript
    };

    private static ParagraphStyle ToDomain(PersistenceParagraphStyleV10 value)
        => ParagraphStyle.Create(
            value.Alignment, value.SpaceBeforePt, value.SpaceAfterPt, value.LineSpacing,
            value.FirstLineIndentMm, value.LeftIndentMm, value.RightIndentMm);

    private static PersistenceParagraphStyleV10 FromDomain(ParagraphStyle value) => new()
    {
        Alignment = value.Alignment, SpaceBeforePt = value.SpaceBeforePt, SpaceAfterPt = value.SpaceAfterPt,
        LineSpacing = value.LineSpacing, FirstLineIndentMm = value.FirstLineIndentMm,
        LeftIndentMm = value.LeftIndentMm, RightIndentMm = value.RightIndentMm
    };

    private static PluginRecoveryRepresentation? ToDomain(PersistenceFallbackV10? value)
        => value is null
            ? null
            : PluginRecoveryRepresentation.Create(
                value.Label, value.PlainText, value.PreviewAssetId, ToPayload(value.ExtensionData));
    private static PersistenceFallbackV10? FromDomain(PluginRecoveryRepresentation? value) => value is null ? null : new()
    { Label = value.Label, PlainText = value.PlainText, PreviewAssetId = value.PreviewAssetId, ExtensionData = ToExtensionData(value.ExtensionData) };

    private static PluginDocumentState ToDomain(PersistencePluginStateV10 value)
        => PluginDocumentState.Create(
            value.PluginId, value.TypeId, value.SchemaVersion,
            PluginPayload.FromJsonObject(value.Data), value.AssetIds, ToPayload(value.ExtensionData));
    private static PersistencePluginStateV10 FromDomain(PluginDocumentState value) => new()
    { PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion, Data = value.Data.ToJsonObject(), AssetIds = value.AssetIds.ToList(), ExtensionData = ToExtensionData(value.ExtensionData) };
    private static PluginQuarantineEntry ToDomain(PersistenceQuarantineV10 value)
        => PluginQuarantineEntry.Create(
            value.Id, value.Scope, value.ContentId, value.PluginId, value.TypeId,
            value.SchemaVersion, value.Reason, PluginPayload.FromJsonObject(value.Data),
            value.AssetIds, ToDomain(value.Fallback), ToPayload(value.ExtensionData));
    private static PersistenceQuarantineV10 FromDomain(PluginQuarantineEntry value) => new()
    {
        Id = value.Id, Scope = value.Scope, ContentId = value.ContentId,
        PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion,
        Reason = value.Reason, Data = value.Data.ToJsonObject(),
        AssetIds = value.AssetIds.ToList(), Fallback = FromDomain(value.RecoveryRepresentation),
        ExtensionData = ToExtensionData(value.ExtensionData)
    };

    private static PluginPayload? ToPayload(Dictionary<string, JsonElement>? source)
        => source is null ? null : PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(source));

    private static Dictionary<string, JsonElement>? ToExtensionData(PluginPayload? source)
        => source is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(source.ToArray());
}
