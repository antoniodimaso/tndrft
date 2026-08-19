using System.Text.Json;
using System.Collections.Immutable;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Plugin.SDK;

namespace MERD.Infrastructure.Storage;

internal static class PersistenceProjectV9Mapper
{
    public static MerdDocument ToDomain(PersistenceProjectV9 source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        CreatedUtc = source.CreatedUtc,
        ModifiedUtc = source.ModifiedUtc,
        Settings = new DocumentSettings
        {
            DefaultFontFamily = source.Settings.DefaultFontFamily,
            DefaultFontSizePt = source.Settings.DefaultFontSizePt,
            SpellCheckEnabled = source.Settings.SpellCheckEnabled,
            CreateBackupOnSave = source.Settings.CreateBackupOnSave,
            ExtensionData = ToPayload(source.Settings.ExtensionData)
        },
        PluginStates = source.PluginStates.Select(ToDomain).ToImmutableArray(),
        PluginQuarantine = source.PluginQuarantine.Select(ToDomain).ToImmutableArray(),
        LastActivePageNodeId = source.LastActivePageNodeId,
        Nodes = source.Nodes.Select(ToDomain).ToImmutableArray(),
        ExtensionData = ToPayload(source.ExtensionData)
    };

    public static PersistenceProjectV9 FromDomain(MerdDocument source) => new()
    {
        Id = source.Id,
        FormatVersion = PersistenceFormatV9.Version,
        Title = source.Title,
        CreatedUtc = source.CreatedUtc,
        ModifiedUtc = source.ModifiedUtc,
        Settings = new PersistenceDocumentSettingsV9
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

    private static DocumentNode ToDomain(PersistenceNodeV9 source) => new()
    {
        Id = source.Id,
        Kind = source.Kind,
        Title = source.Title,
        Children = source.Children.Select(ToDomain).ToImmutableArray(),
        Page = source.Page is null ? null : ToDomain(source.Page),
        ExtensionData = ToPayload(source.ExtensionData)
    };

    private static PersistenceNodeV9 FromDomain(DocumentNode source) => new()
    {
        Id = source.Id,
        Kind = source.Kind,
        Title = source.Title,
        Children = source.Children.Select(FromDomain).ToList(),
        Page = source.Page is null ? null : FromDomain(source.Page),
        ExtensionData = ToExtensionData(source.ExtensionData)
    };

    private static PageContent ToDomain(PersistencePageV9 source) => new()
    {
        Id = source.Id,
        Settings = new PageSettings
        {
            WidthMm = source.Settings.WidthMm, HeightMm = source.Settings.HeightMm,
            MarginTopMm = source.Settings.MarginTopMm, MarginRightMm = source.Settings.MarginRightMm,
            MarginBottomMm = source.Settings.MarginBottomMm, MarginLeftMm = source.Settings.MarginLeftMm,
            BackgroundHex = source.Settings.BackgroundHex, ExtensionData = ToPayload(source.Settings.ExtensionData)
        },
        Blocks = source.Blocks.Select(ToDomain).ToImmutableArray(),
        ExtensionData = ToPayload(source.ExtensionData)
    };

    private static PersistencePageV9 FromDomain(PageContent source) => new()
    {
        Id = source.Id,
        Settings = new PersistencePageSettingsV9
        {
            WidthMm = source.Settings.WidthMm, HeightMm = source.Settings.HeightMm,
            MarginTopMm = source.Settings.MarginTopMm, MarginRightMm = source.Settings.MarginRightMm,
            MarginBottomMm = source.Settings.MarginBottomMm, MarginLeftMm = source.Settings.MarginLeftMm,
            BackgroundHex = source.Settings.BackgroundHex, ExtensionData = ToExtensionData(source.Settings.ExtensionData)
        },
        Blocks = source.Blocks.Select(FromDomain).ToList(),
        ExtensionData = ToExtensionData(source.ExtensionData)
    };

    private static DocumentBlock ToDomain(PersistenceBlockV9 source) => source switch
    {
        PersistenceParagraphV9 value => new ParagraphBlock { Id = value.Id, Role = value.Role, Style = ToDomain(value.Style), Runs = value.Runs.Select(ToDomain).ToImmutableArray() },
        PersistenceListV9 value => new ListBlock
        {
            Id = value.Id, Ordered = value.Ordered, StartIndex = value.StartIndex,
            Items = value.Items.Select(item => new ListItemContent { Id = item.Id, Style = ToDomain(item.Style), Runs = item.Runs.Select(ToDomain).ToImmutableArray() }).ToImmutableArray()
        },
        PersistenceRuleV9 value => new HorizontalRuleBlock { Id = value.Id, ThicknessPt = value.ThicknessPt, ColorHex = value.ColorHex },
        PersistencePluginBlockV9 value => new PluginBlock
        {
            Id = value.Id, PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion,
            Data = PluginPayload.FromJsonObject(value.Data), AssetIds = value.AssetIds.ToImmutableArray(),
            Fallback = ToDomain(value.Fallback), ExtensionData = ToPayload(value.ExtensionData)
        },
        _ => throw new InvalidDataException($"Unsupported persistence block '{source.GetType().Name}'.")
    };

    private static PersistenceBlockV9 FromDomain(DocumentBlock source) => source switch
    {
        ParagraphBlock value => new PersistenceParagraphV9 { Id = value.Id, Role = value.Role, Style = FromDomain(value.Style), Runs = value.Runs.Select(FromDomain).ToList() },
        ListBlock value => new PersistenceListV9
        {
            Id = value.Id, Ordered = value.Ordered, StartIndex = value.StartIndex,
            Items = value.Items.Select(item => new PersistenceListItemV9 { Id = item.Id, Style = FromDomain(item.Style), Runs = item.Runs.Select(FromDomain).ToList() }).ToList()
        },
        HorizontalRuleBlock value => new PersistenceRuleV9 { Id = value.Id, ThicknessPt = value.ThicknessPt, ColorHex = value.ColorHex },
        PluginBlock value => new PersistencePluginBlockV9
        {
            Id = value.Id, PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion,
            Data = value.Data.ToJsonObject(), AssetIds = value.AssetIds.ToList(),
            Fallback = FromDomain(value.Fallback), ExtensionData = ToExtensionData(value.ExtensionData)
        },
        _ => throw new InvalidDataException($"Unsupported Domain block '{source.GetType().Name}'.")
    };

    private static InlineRun ToDomain(PersistenceRunV9 source) => new()
    {
        Id = source.Id, Text = source.Text, Style = ToDomain(source.Style),
        PluginContent = source.PluginContent is null ? null : new PluginInlineContent
        {
            PluginId = source.PluginContent.PluginId, TypeId = source.PluginContent.TypeId,
            SchemaVersion = source.PluginContent.SchemaVersion,
            Data = PluginPayload.FromJsonObject(source.PluginContent.Data),
            AssetIds = source.PluginContent.AssetIds.ToImmutableArray(), Fallback = ToDomain(source.PluginContent.Fallback),
            ExtensionData = ToPayload(source.PluginContent.ExtensionData)
        }
    };

    private static PersistenceRunV9 FromDomain(InlineRun source) => new()
    {
        Id = source.Id, Text = source.Text, Style = FromDomain(source.Style),
        PluginContent = source.PluginContent is null ? null : new PersistencePluginInlineV9
        {
            PluginId = source.PluginContent.PluginId, TypeId = source.PluginContent.TypeId,
            SchemaVersion = source.PluginContent.SchemaVersion, Data = source.PluginContent.Data.ToJsonObject(),
            AssetIds = source.PluginContent.AssetIds.ToList(), Fallback = FromDomain(source.PluginContent.Fallback),
            ExtensionData = ToExtensionData(source.PluginContent.ExtensionData)
        }
    };

    private static TextStyle ToDomain(PersistenceTextStyleV9 value) => new()
    {
        FontFamily = value.FontFamily, FontSizePt = value.FontSizePt, ForegroundHex = value.ForegroundHex,
        HighlightHex = value.HighlightHex, Bold = value.Bold, Italic = value.Italic, Underline = value.Underline,
        Strikethrough = value.Strikethrough, Code = value.Code, Superscript = value.Superscript, Subscript = value.Subscript
    };

    private static PersistenceTextStyleV9 FromDomain(TextStyle value) => new()
    {
        FontFamily = value.FontFamily, FontSizePt = value.FontSizePt, ForegroundHex = value.ForegroundHex,
        HighlightHex = value.HighlightHex, Bold = value.Bold, Italic = value.Italic, Underline = value.Underline,
        Strikethrough = value.Strikethrough, Code = value.Code, Superscript = value.Superscript, Subscript = value.Subscript
    };

    private static ParagraphStyle ToDomain(PersistenceParagraphStyleV9 value) => new()
    {
        Alignment = value.Alignment, SpaceBeforePt = value.SpaceBeforePt, SpaceAfterPt = value.SpaceAfterPt,
        LineSpacing = value.LineSpacing, FirstLineIndentMm = value.FirstLineIndentMm,
        LeftIndentMm = value.LeftIndentMm, RightIndentMm = value.RightIndentMm
    };

    private static PersistenceParagraphStyleV9 FromDomain(ParagraphStyle value) => new()
    {
        Alignment = value.Alignment, SpaceBeforePt = value.SpaceBeforePt, SpaceAfterPt = value.SpaceAfterPt,
        LineSpacing = value.LineSpacing, FirstLineIndentMm = value.FirstLineIndentMm,
        LeftIndentMm = value.LeftIndentMm, RightIndentMm = value.RightIndentMm
    };

    private static PluginContentFallback? ToDomain(PersistenceFallbackV9? value) => value is null ? null : new()
    { Label = value.Label, PlainText = value.PlainText, PreviewAssetId = value.PreviewAssetId, ExtensionData = ToPayload(value.ExtensionData) };
    private static PersistenceFallbackV9? FromDomain(PluginContentFallback? value) => value is null ? null : new()
    { Label = value.Label, PlainText = value.PlainText, PreviewAssetId = value.PreviewAssetId, ExtensionData = ToExtensionData(value.ExtensionData) };

    private static PluginDocumentState ToDomain(PersistencePluginStateV9 value) => new()
    { PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion, Data = PluginPayload.FromJsonObject(value.Data), AssetIds = value.AssetIds.ToImmutableArray(), ExtensionData = ToPayload(value.ExtensionData) };
    private static PersistencePluginStateV9 FromDomain(PluginDocumentState value) => new()
    { PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion, Data = value.Data.ToJsonObject(), AssetIds = value.AssetIds.ToList(), ExtensionData = ToExtensionData(value.ExtensionData) };
    private static PluginQuarantineEntry ToDomain(PersistenceQuarantineV9 value) => new()
    {
        Id = value.Id, Scope = value.Scope, ContentId = value.ContentId,
        PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion,
        Reason = value.Reason, Data = PluginPayload.FromJsonObject(value.Data),
        AssetIds = value.AssetIds.ToImmutableArray(), Fallback = ToDomain(value.Fallback),
        ExtensionData = ToPayload(value.ExtensionData)
    };
    private static PersistenceQuarantineV9 FromDomain(PluginQuarantineEntry value) => new()
    {
        Id = value.Id, Scope = value.Scope, ContentId = value.ContentId,
        PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion,
        Reason = value.Reason, Data = value.Data.ToJsonObject(),
        AssetIds = value.AssetIds.ToList(), Fallback = FromDomain(value.Fallback),
        ExtensionData = ToExtensionData(value.ExtensionData)
    };

    private static PluginPayload? ToPayload(Dictionary<string, JsonElement>? source)
        => source is null ? null : PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(source));

    private static Dictionary<string, JsonElement>? ToExtensionData(PluginPayload? source)
        => source is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(source.ToArray());
}
