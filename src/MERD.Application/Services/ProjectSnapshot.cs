using System.Text.Json;
using MERD.Domain.Blocks;
using MERD.Domain;
using MERD.Domain.Documents;
using MERD.Domain.Styling;

namespace MERD.Application.Services;

public static class ProjectSnapshot
{
    public static MerdProject Create(MerdProject source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var snapshot = new MerdProject { Document = CloneDocument(source.Document) };
        foreach (var (id, asset) in source.Assets)
        {
            snapshot.Assets.Add(id, asset);
        }
        return snapshot;
    }

    private static MerdDocument CloneDocument(MerdDocument source) => new()
    {
        Id = source.Id,
        FormatVersion = source.FormatVersion,
        Title = source.Title,
        CreatedUtc = source.CreatedUtc,
        ModifiedUtc = source.ModifiedUtc,
        Settings = new DocumentSettings
        {
            DefaultFontFamily = source.Settings.DefaultFontFamily,
            DefaultFontSizePt = source.Settings.DefaultFontSizePt,
            SpellCheckEnabled = source.Settings.SpellCheckEnabled,
            CreateBackupOnSave = source.Settings.CreateBackupOnSave,
            ExtensionData = CloneExtensionData(source.Settings.ExtensionData)
        },
        PluginStates = source.PluginStates.Select(CloneState).ToList(),
        PluginQuarantine = source.PluginQuarantine.Select(CloneQuarantine).ToList(),
        LastActivePageNodeId = source.LastActivePageNodeId,
        Nodes = source.Nodes.Select(CloneNode).ToList(),
        ExtensionData = CloneExtensionData(source.ExtensionData)
    };

    private static DocumentNode CloneNode(DocumentNode source) => new()
    {
        Id = source.Id,
        Kind = source.Kind,
        Title = source.Title,
        Children = source.Children.Select(CloneNode).ToList(),
        Page = source.Page is null ? null : ClonePage(source.Page),
        ExtensionData = CloneExtensionData(source.ExtensionData)
    };

    private static PageContent ClonePage(PageContent source) => new()
    {
        Id = source.Id,
        Settings = new PageSettings
        {
            WidthMm = source.Settings.WidthMm,
            HeightMm = source.Settings.HeightMm,
            MarginTopMm = source.Settings.MarginTopMm,
            MarginRightMm = source.Settings.MarginRightMm,
            MarginBottomMm = source.Settings.MarginBottomMm,
            MarginLeftMm = source.Settings.MarginLeftMm,
            BackgroundHex = source.Settings.BackgroundHex,
            ExtensionData = CloneExtensionData(source.Settings.ExtensionData)
        },
        Blocks = source.Blocks.Select(CloneBlock).ToList(),
        ExtensionData = CloneExtensionData(source.ExtensionData)
    };

    private static DocumentBlock CloneBlock(DocumentBlock source) => source switch
    {
        ParagraphBlock paragraph => new ParagraphBlock
        {
            Id = paragraph.Id,
            Role = paragraph.Role,
            Style = CloneStyle(paragraph.Style),
            Runs = paragraph.Runs.Select(CloneRun).ToList()
        },
        ListBlock list => new ListBlock
        {
            Id = list.Id,
            Ordered = list.Ordered,
            StartIndex = list.StartIndex,
            Items = list.Items.Select(item => new ListItemContent
            {
                Id = item.Id,
                Style = CloneStyle(item.Style),
                Runs = item.Runs.Select(CloneRun).ToList()
            }).ToList()
        },
        HorizontalRuleBlock rule => new HorizontalRuleBlock
        {
            Id = rule.Id,
            ThicknessPt = rule.ThicknessPt,
            ColorHex = rule.ColorHex
        },
        PluginBlock plugin => new PluginBlock
        {
            Id = plugin.Id,
            PluginId = plugin.PluginId,
            TypeId = plugin.TypeId,
            SchemaVersion = plugin.SchemaVersion,
            Data = plugin.Data.DeepClone().AsObject(),
            AssetIds = plugin.AssetIds.ToList(),
            Fallback = CloneFallback(plugin.Fallback),
            ExtensionData = CloneExtensionData(plugin.ExtensionData)
        },
        _ => throw new InvalidDataException($"Unsupported document block '{source.GetType().Name}'.")
    };

    private static InlineRun CloneRun(InlineRun source) => new()
    {
        Id = source.Id,
        Text = source.Text,
        PluginContent = source.PluginContent is null ? null : new PluginInlineContent
        {
            PluginId = source.PluginContent.PluginId,
            TypeId = source.PluginContent.TypeId,
            SchemaVersion = source.PluginContent.SchemaVersion,
            Data = source.PluginContent.Data.DeepClone().AsObject(),
            AssetIds = source.PluginContent.AssetIds.ToList(),
            Fallback = CloneFallback(source.PluginContent.Fallback),
            ExtensionData = CloneExtensionData(source.PluginContent.ExtensionData)
        },
        Style = source.Style.Clone()
    };

    private static ParagraphStyle CloneStyle(ParagraphStyle source) => new()
    {
        Alignment = source.Alignment,
        SpaceBeforePt = source.SpaceBeforePt,
        SpaceAfterPt = source.SpaceAfterPt,
        LineSpacing = source.LineSpacing,
        FirstLineIndentMm = source.FirstLineIndentMm,
        LeftIndentMm = source.LeftIndentMm,
        RightIndentMm = source.RightIndentMm
    };

    private static PluginContentFallback? CloneFallback(PluginContentFallback? source) => source is null ? null : new()
    {
        Label = source.Label,
        PlainText = source.PlainText,
        PreviewAssetId = source.PreviewAssetId,
        ExtensionData = CloneExtensionData(source.ExtensionData)
    };

    private static PluginDocumentState CloneState(PluginDocumentState source) => new()
    {
        PluginId = source.PluginId,
        TypeId = source.TypeId,
        SchemaVersion = source.SchemaVersion,
        Data = source.Data.DeepClone().AsObject(),
        AssetIds = source.AssetIds.ToList(),
        ExtensionData = CloneExtensionData(source.ExtensionData)
    };

    private static PluginQuarantineEntry CloneQuarantine(PluginQuarantineEntry source) => new()
    {
        Id = source.Id,
        Kind = source.Kind,
        PluginId = source.PluginId,
        TypeId = source.TypeId,
        SchemaVersion = source.SchemaVersion,
        Reason = source.Reason,
        Data = source.Data.DeepClone().AsObject()
    };

    private static Dictionary<string, JsonElement>? CloneExtensionData(Dictionary<string, JsonElement>? source)
        => source?.ToDictionary(item => item.Key, item => item.Value.Clone(), StringComparer.Ordinal);
}
