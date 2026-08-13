using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Styling;
using MERD.Extensibility.Contributions;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.PluginAdapters.Dictionary;

/// <summary>
/// Maps the Dictionary plug-in payload to and from its editor node.
///
/// The nested definition content deliberately uses an explicit, small JSON
/// representation. Serializing <see cref="DocumentBlock"/> directly would
/// require polymorphic CLR metadata and would fail now that the Domain model
/// is immutable and persistence-independent.
/// </summary>
internal static class DefinitionContentAdapter
{
    public static JsonObject ToEditor(PluginBlock block, IMerdEditorMappingContext context)
    {
        var content = new JsonArray();
        foreach (var child in ReadBlocks(block.Data["blocks"] as JsonArray))
            content.Add(context.ToEditorNode(child));
        if (content.Count == 0) content.Add(context.ToEditorNode(ParagraphBlock.FromText(string.Empty)));

        return new JsonObject
        {
            ["type"] = "definitionBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["term"] = block.Data["term"]?.GetValue<string>() ?? block.Fallback?.Label ?? "Definition"
            },
            ["content"] = content
        };
    }

    public static PluginBlock FromEditor(JsonObject node, IMerdEditorMappingContext context)
    {
        var attrs = node["attrs"] as JsonObject;
        var blocks = (node["content"] as JsonArray)?.OfType<JsonObject>()
            .Select(context.FromEditorNode)
            .Where(block => block is not null)
            .Select(block => block!)
            .ToList() ?? [];
        if (blocks.Count == 0) blocks.Add(ParagraphBlock.FromText(string.Empty));

        var term = attrs?["term"]?.GetValue<string>()?.Trim() ?? "Definition";
        return new PluginBlock
        {
            Id = TryReadGuid(attrs?["blockId"]) ?? Guid.NewGuid(),
            Data = PluginPayload.FromJsonObject(new JsonObject
            {
                ["term"] = term,
                ["blocks"] = SerializeBlocks(blocks)
            }),
            Fallback = new PluginContentFallback
            {
                Label = term,
                PlainText = string.Join(Environment.NewLine, blocks.Select(BlockText))
            }
        };
    }

    private static JsonArray SerializeBlocks(IEnumerable<DocumentBlock> blocks)
    {
        var result = new JsonArray();
        foreach (var block in blocks) result.Add(SerializeBlock(block));
        return result;
    }

    private static JsonObject SerializeBlock(DocumentBlock block) => block switch
    {
        ParagraphBlock paragraph => new JsonObject
        {
            ["type"] = "paragraph",
            ["id"] = paragraph.Id.ToString("D"),
            ["role"] = paragraph.Role.ToString(),
            ["style"] = SerializeParagraphStyle(paragraph.Style),
            ["runs"] = SerializeRuns(paragraph.Runs)
        },
        ListBlock list => new JsonObject
        {
            ["type"] = "list",
            ["id"] = list.Id.ToString("D"),
            ["ordered"] = list.Ordered,
            ["startIndex"] = list.StartIndex,
            ["items"] = new JsonArray(list.Items.Select(SerializeListItem).ToArray())
        },
        HorizontalRuleBlock rule => new JsonObject
        {
            ["type"] = "horizontalRule",
            ["id"] = rule.Id.ToString("D"),
            ["thicknessPt"] = rule.ThicknessPt,
            ["colorHex"] = rule.ColorHex
        },
        PluginBlock plugin => SerializePluginBlock(plugin),
        _ => throw new InvalidDataException($"Unsupported nested Dictionary block '{block.GetType().Name}'.")
    };

    private static JsonObject SerializeListItem(ListItemContent item) => new()
    {
        ["id"] = item.Id.ToString("D"),
        ["style"] = SerializeParagraphStyle(item.Style),
        ["runs"] = SerializeRuns(item.Runs)
    };

    private static JsonArray SerializeRuns(IEnumerable<InlineRun> runs)
    {
        var result = new JsonArray();
        foreach (var run in runs)
        {
            var item = new JsonObject
            {
                ["id"] = run.Id.ToString("D"),
                ["text"] = run.Text,
                ["style"] = SerializeTextStyle(run.Style)
            };
            if (run.PluginContent is { } plugin) item["pluginContent"] = SerializeInlinePlugin(plugin);
            result.Add(item);
        }
        return result;
    }

    private static JsonObject SerializePluginBlock(PluginBlock block) => new()
    {
        ["type"] = "plugin",
        ["id"] = block.Id.ToString("D"),
        ["pluginId"] = block.PluginId,
        ["typeId"] = block.TypeId,
        ["schemaVersion"] = block.SchemaVersion,
        ["data"] = block.Data.DeepClone(),
        ["assetIds"] = SerializeGuidArray(block.AssetIds),
        ["fallback"] = SerializeFallback(block.Fallback),
        ["extensionData"] = block.ExtensionData?.DeepClone()
    };

    private static JsonObject SerializeInlinePlugin(PluginInlineContent content) => new()
    {
        ["pluginId"] = content.PluginId,
        ["typeId"] = content.TypeId,
        ["schemaVersion"] = content.SchemaVersion,
        ["data"] = content.Data.DeepClone(),
        ["assetIds"] = SerializeGuidArray(content.AssetIds),
        ["fallback"] = SerializeFallback(content.Fallback),
        ["extensionData"] = content.ExtensionData?.DeepClone()
    };

    private static JsonArray SerializeGuidArray(IEnumerable<Guid> ids)
    {
        var result = new JsonArray();
        foreach (var id in ids) result.Add(id.ToString("D"));
        return result;
    }

    private static JsonObject? SerializeFallback(PluginContentFallback? fallback)
    {
        if (fallback is null) return null;
        var result = fallback.ExtensionData?.DeepClone() ?? [];
        result["label"] = fallback.Label;
        if (fallback.PlainText is not null) result["plainText"] = fallback.PlainText;
        if (fallback.PreviewAssetId is not null) result["previewAssetId"] = fallback.PreviewAssetId.Value.ToString("D");
        return result;
    }

    private static JsonObject SerializeTextStyle(TextStyle style) => new()
    {
        ["fontFamily"] = style.FontFamily,
        ["fontSizePt"] = style.FontSizePt,
        ["foregroundHex"] = style.ForegroundHex,
        ["highlightHex"] = style.HighlightHex,
        ["bold"] = style.Bold,
        ["italic"] = style.Italic,
        ["underline"] = style.Underline,
        ["strikethrough"] = style.Strikethrough,
        ["code"] = style.Code,
        ["superscript"] = style.Superscript,
        ["subscript"] = style.Subscript
    };

    private static JsonObject SerializeParagraphStyle(ParagraphStyle style) => new()
    {
        ["alignment"] = style.Alignment.ToString(),
        ["spaceBeforePt"] = style.SpaceBeforePt,
        ["spaceAfterPt"] = style.SpaceAfterPt,
        ["lineSpacing"] = style.LineSpacing,
        ["firstLineIndentMm"] = style.FirstLineIndentMm,
        ["leftIndentMm"] = style.LeftIndentMm,
        ["rightIndentMm"] = style.RightIndentMm
    };

    private static List<DocumentBlock> ReadBlocks(JsonArray? source)
    {
        var blocks = new List<DocumentBlock>();
        foreach (var item in source?.OfType<JsonObject>() ?? [])
        {
            var type = item["$type"]?.GetValue<string>()
                ?? item["type"]?.GetValue<string>()
                ?? item["kind"]?.GetValue<string>();
            var id = TryReadGuid(item["id"]) ?? Guid.NewGuid();
            switch (type?.ToLowerInvariant())
            {
                case "paragraph":
                case "text":
                    var runs = ReadRuns(item["runs"] as JsonArray);
                    if (runs.Length == 0)
                        runs = [new InlineRun { Text = item["text"]?.GetValue<string>() ?? string.Empty }];
                    blocks.Add(new ParagraphBlock
                    {
                        Id = id,
                        Role = ReadEnum(item["role"], ParagraphRole.Normal),
                        Style = ReadParagraphStyle(item["style"] as JsonObject),
                        Runs = runs
                    });
                    break;
                case "list":
                    blocks.Add(ReadList(item, id));
                    break;
                case "plugin":
                    blocks.Add(ReadPlugin(item, id));
                    break;
                case "horizontalrule":
                case "rule":
                    blocks.Add(new HorizontalRuleBlock
                    {
                        Id = id,
                        ThicknessPt = ReadDouble(item["thicknessPt"], 1),
                        ColorHex = item["colorHex"]?.GetValue<string>() ?? "#FF000000"
                    });
                    break;
                default:
                    if (item["text"]?.GetValue<string>() is { } text)
                        blocks.Add(new ParagraphBlock { Id = id, Runs = [new InlineRun { Text = text }] });
                    break;
            }
        }
        return blocks;
    }

    private static ImmutableArray<InlineRun> ReadRuns(JsonArray? source)
        => source?.OfType<JsonObject>().Select(item => new InlineRun
        {
            Id = TryReadGuid(item["id"]) ?? Guid.NewGuid(),
            Text = item["text"]?.GetValue<string>() ?? string.Empty,
            Style = ReadTextStyle(item["style"] as JsonObject),
            PluginContent = ReadInlinePlugin(item["pluginContent"] as JsonObject)
        }).ToImmutableArray() ?? [];

    private static ListBlock ReadList(JsonObject item, Guid id) => new()
    {
        Id = id,
        Ordered = item["ordered"]?.GetValue<bool>() ?? false,
        StartIndex = item["startIndex"]?.GetValue<int>() ?? 1,
        Items = ((item["items"] as JsonArray)?.OfType<JsonObject>() ?? []).Select(raw => new ListItemContent
        {
            Id = TryReadGuid(raw["id"]) ?? Guid.NewGuid(),
            Style = ReadParagraphStyle(raw["style"] as JsonObject),
            Runs = ReadRuns(raw["runs"] as JsonArray)
        }).ToImmutableArray()
    };

    private static PluginBlock ReadPlugin(JsonObject item, Guid id) => new()
    {
        Id = id,
        PluginId = item["pluginId"]?.GetValue<string>() ?? string.Empty,
        TypeId = item["typeId"]?.GetValue<string>() ?? string.Empty,
        SchemaVersion = item["schemaVersion"]?.GetValue<int>() ?? 1,
        Data = ReadPayload(item["data"] as JsonObject),
        AssetIds = ReadGuidArray(item["assetIds"] as JsonArray),
        Fallback = ReadFallback(item["fallback"] as JsonObject),
        ExtensionData = ReadPayloadOrNull(item["extensionData"] as JsonObject)
    };

    private static PluginInlineContent? ReadInlinePlugin(JsonObject? item)
        => item is null ? null : new PluginInlineContent
        {
            PluginId = item["pluginId"]?.GetValue<string>() ?? string.Empty,
            TypeId = item["typeId"]?.GetValue<string>() ?? string.Empty,
            SchemaVersion = item["schemaVersion"]?.GetValue<int>() ?? 1,
            Data = ReadPayload(item["data"] as JsonObject),
            AssetIds = ReadGuidArray(item["assetIds"] as JsonArray),
            Fallback = ReadFallback(item["fallback"] as JsonObject),
            ExtensionData = ReadPayloadOrNull(item["extensionData"] as JsonObject)
        };

    private static PluginContentFallback? ReadFallback(JsonObject? item)
    {
        if (item is null) return null;
        var extensionData = item.DeepClone().AsObject();
        extensionData.Remove("label");
        extensionData.Remove("plainText");
        extensionData.Remove("previewAssetId");
        return new PluginContentFallback
        {
            Label = item["label"]?.GetValue<string>() ?? "Plug-in content",
            PlainText = item["plainText"]?.GetValue<string>(),
            PreviewAssetId = TryReadGuid(item["previewAssetId"]),
            ExtensionData = ReadPayloadOrNull(extensionData)
        };
    }

    private static PluginPayload ReadPayload(JsonObject? value)
        => value is null ? PluginPayload.EmptyObject : PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));

    private static PluginPayload? ReadPayloadOrNull(JsonObject? value)
        => value is null || value.Count == 0
            ? null
            : PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));

    private static ImmutableArray<Guid> ReadGuidArray(JsonArray? values)
        => values?.Select(TryReadGuid).Where(id => id is not null).Select(id => id!.Value).Distinct().ToImmutableArray() ?? [];

    private static TextStyle ReadTextStyle(JsonObject? value) => new()
    {
        FontFamily = value?["fontFamily"]?.GetValue<string>() ?? TextStyle.DefaultFontFamily,
        FontSizePt = ReadDouble(value?["fontSizePt"], TextStyle.DefaultFontSizePt),
        ForegroundHex = value?["foregroundHex"]?.GetValue<string>() ?? "#FF000000",
        HighlightHex = value?["highlightHex"]?.GetValue<string>(),
        Bold = value?["bold"]?.GetValue<bool>() ?? false,
        Italic = value?["italic"]?.GetValue<bool>() ?? false,
        Underline = value?["underline"]?.GetValue<bool>() ?? false,
        Strikethrough = value?["strikethrough"]?.GetValue<bool>() ?? false,
        Code = value?["code"]?.GetValue<bool>() ?? false,
        Superscript = value?["superscript"]?.GetValue<bool>() ?? false,
        Subscript = value?["subscript"]?.GetValue<bool>() ?? false
    };

    private static ParagraphStyle ReadParagraphStyle(JsonObject? value) => new()
    {
        Alignment = ReadEnum(value?["alignment"], ParagraphAlignment.Left),
        SpaceBeforePt = ReadDouble(value?["spaceBeforePt"], 0),
        SpaceAfterPt = ReadDouble(value?["spaceAfterPt"], 6),
        LineSpacing = ReadDouble(value?["lineSpacing"], 1.15),
        FirstLineIndentMm = ReadDouble(value?["firstLineIndentMm"], 0),
        LeftIndentMm = ReadDouble(value?["leftIndentMm"], 0),
        RightIndentMm = ReadDouble(value?["rightIndentMm"], 0)
    };

    private static T ReadEnum<T>(JsonNode? value, T fallback) where T : struct, Enum
        => Enum.TryParse<T>(value?.GetValue<string>(), true, out var parsed) ? parsed : fallback;

    private static double ReadDouble(JsonNode? value, double fallback)
        => value?.GetValue<double?>() is { } result && double.IsFinite(result) ? result : fallback;

    private static Guid? TryReadGuid(JsonNode? value)
        => Guid.TryParse(value?.GetValue<string>(), out var result) && result != Guid.Empty ? result : null;

    private static string BlockText(DocumentBlock block) => block switch
    {
        ParagraphBlock paragraph => string.Concat(paragraph.Runs.Select(RunText)),
        ListBlock list => string.Join(Environment.NewLine, list.Items.Select(item => string.Concat(item.Runs.Select(RunText)))),
        PluginBlock plugin => plugin.Fallback?.PlainText ?? plugin.Fallback?.Label ?? string.Empty,
        _ => string.Empty
    };

    private static string RunText(InlineRun run)
        => run.PluginContent?.Fallback?.PlainText ?? run.Text;
}
