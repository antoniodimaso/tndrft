using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Application.Abstractions;
using MERD.Extensibility.Registry;

namespace MERD.Avalonia.Editor;

/// <summary>
/// Converts the platform-neutral MERD document model to and from Tiptap JSON.
/// No Avalonia or WebView types cross this boundary.
/// </summary>
public sealed class TiptapDocumentMapper
{
    private readonly IReadOnlyMerdPluginRegistry _plugins;
    private readonly IErrorHandler? _errors;

    public TiptapDocumentMapper(IReadOnlyMerdPluginRegistry plugins, IErrorHandler? errors = null)
    {
        _plugins = plugins;
        _errors = errors;
    }
    public JsonObject CreateLoadPayload(PageContent page, MerdProject project)
    {
        var assets = new JsonObject();
        foreach (var assetId in DocumentAssetReferences.Collect(page))
        {
            if (!project.Assets.TryGetValue(assetId, out var asset))
            {
                continue;
            }
            assets[asset.Id.ToString("D")] = $"data:{asset.MediaType};base64,{Convert.ToBase64String(asset.Data)}";
        }

        return new JsonObject
        {
            ["pageId"] = page.Id.ToString("D"),
            ["document"] = ToTiptapDocument(page),
            ["assets"] = assets,
            ["page"] = new JsonObject
            {
                ["widthMm"] = page.Settings.WidthMm,
                ["heightMm"] = page.Settings.HeightMm,
                ["marginTopMm"] = page.Settings.MarginTopMm,
                ["marginRightMm"] = page.Settings.MarginRightMm,
                ["marginBottomMm"] = page.Settings.MarginBottomMm,
                ["marginLeftMm"] = page.Settings.MarginLeftMm,
                ["background"] = ToCssColor(page.Settings.BackgroundHex)
            }
        };
    }

    public JsonObject CreateImagePayload(ImageBlock image, MerdProject project)
    {
        var asset = project.FindAsset(image.AssetId)
            ?? throw new InvalidOperationException("The image asset is missing from the project.");

        return new JsonObject
        {
            ["node"] = ToImageNode(image),
            ["assetId"] = image.AssetId.ToString("D"),
            ["source"] = $"data:{asset.MediaType};base64,{Convert.ToBase64String(asset.Data)}"
        };
    }

    public JsonObject CreatePluginBlockPayload(PluginBlock block, MerdProject project)
        => CreatePluginContentPayload(ToNode(block), block.AssetIds, block.Fallback, project);

    public JsonObject CreatePluginInlinePayload(PluginInlineContent content, MerdProject project)
        => CreatePluginContentPayload(ToPluginInlineNode(content), content.AssetIds, content.Fallback, project);

    private static JsonObject CreatePluginContentPayload(
        JsonObject node,
        IEnumerable<Guid> assetIds,
        PluginContentFallback? fallback,
        MerdProject project)
    {
        var identifiers = assetIds.Where(id => id != Guid.Empty).ToHashSet();
        if (fallback?.PreviewAssetId is Guid preview && preview != Guid.Empty)
        {
            identifiers.Add(preview);
        }

        var assets = new JsonObject();
        foreach (var identifier in identifiers)
        {
            var asset = project.FindAsset(identifier)
                ?? throw new InvalidOperationException($"Plug-in content references missing asset '{identifier}'.");
            assets[identifier.ToString("D")] = $"data:{asset.MediaType};base64,{Convert.ToBase64String(asset.Data)}";
        }

        return new JsonObject
        {
            ["node"] = node,
            ["assets"] = assets
        };
    }

    public JsonObject ToTiptapDocument(PageContent page)
    {
        var content = new JsonArray();
        foreach (var block in page.Blocks)
        {
            content.Add(ToNode(block));
        }

        if (content.Count == 0)
        {
            content.Add(ToNode(ParagraphBlock.FromText(string.Empty)));
        }

        return new JsonObject
        {
            ["type"] = "doc",
            ["content"] = content
        };
    }

    public void ApplyTiptapDocument(JsonNode? document, PageContent target)
    {
        if (document is not JsonObject root || root["type"]?.GetValue<string>() != "doc")
        {
            throw new InvalidDataException("The editor returned an invalid Tiptap document.");
        }

        var blocks = new List<DocumentBlock>();
        if (root["content"] is JsonArray content)
        {
            foreach (var node in content.OfType<JsonObject>())
            {
                var block = FromNode(node);
                if (block is not null)
                {
                    blocks.Add(block);
                }
            }
        }

        target.Blocks.Clear();
        target.Blocks.AddRange(blocks.Count == 0 ? [ParagraphBlock.FromText(string.Empty)] : blocks);
    }

    public JsonObject ToNode(DocumentBlock block) => block switch
    {
        ParagraphBlock paragraph => ToParagraphNode(paragraph),
        ListBlock list => ToListNode(list),
        ImageBlock image => ToImageNode(image),
        MathBlock math => new JsonObject
        {
            ["type"] = "mathBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = math.Id.ToString("D"),
                ["latex"] = math.Latex,
                ["displayMode"] = math.DisplayMode,
                ["align"] = AlignmentName(math.Alignment)
            }
        },
        DrawingBlock drawing => new JsonObject
        {
            ["type"] = "drawingBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = drawing.Id.ToString("D"),
                ["widthMm"] = drawing.WidthMm,
                ["heightMm"] = drawing.HeightMm,
                ["align"] = AlignmentName(drawing.Alignment),
                ["background"] = ToCssColor(drawing.BackgroundHex),
                ["strokes"] = ToStrokes(drawing.Strokes)
            }
        },
        HorizontalRuleBlock rule => new JsonObject
        {
            ["type"] = "horizontalRule",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = rule.Id.ToString("D"),
                ["thicknessPt"] = rule.ThicknessPt,
                ["color"] = ToCssColor(rule.ColorHex)
            }
        },
        DefinitionBlock definition => ToDefinitionNode(definition),
        PluginBlock plugin => ToPluginBlockNode(plugin),
        _ => throw new NotSupportedException($"Unsupported MERD block: {block.GetType().Name}")
    };


    private JsonObject ToPluginBlockNode(PluginBlock block)
    {
        if (_plugins.TryGetDocumentBlock(block.PluginId, block.TypeId, out var registered)
            && registered is not null
            && IsSupportedSchema(block.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            && registered.Contribution.ToEditorNode is { } mapper)
        {
            try
            {
                var node = mapper(block)
                    ?? throw new InvalidDataException("The plug-in block mapper returned no editor node.");
                ValidateMappedNode(node, registered.Contribution.EditorNodeType, registered.Contribution.Id);
                AttachPluginState(node, CreatePluginBlockState(block));
                return node;
            }
            catch (Exception exception)
            {
                _errors?.Report(exception, $"map plug-in block '{block.PluginId}:{block.TypeId}' to the editor", notifyUser: false);
            }
        }

        return new JsonObject
        {
            ["type"] = "pluginBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["pluginId"] = block.PluginId,
                ["typeId"] = block.TypeId,
                ["schemaVersion"] = block.SchemaVersion,
                ["data"] = block.Data.DeepClone(),
                ["assetIds"] = ToGuidArray(block.AssetIds),
                ["fallback"] = ToFallback(block.Fallback),
                ["extensionData"] = ToExtensionData(block.ExtensionData),
                ["available"] = registered is not null
                    && IsSupportedSchema(block.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            }
        };
    }

    private PluginBlock FromPluginBlockNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        return new PluginBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            PluginId = attrs?["pluginId"]?.GetValue<string>() ?? string.Empty,
            TypeId = attrs?["typeId"]?.GetValue<string>() ?? string.Empty,
            SchemaVersion = Math.Max(1, attrs?["schemaVersion"]?.GetValue<int?>() ?? 1),
            Data = (attrs?["data"] as JsonObject)?.DeepClone() as JsonObject ?? [],
            AssetIds = ParseGuidArray(attrs?["assetIds"] as JsonArray),
            Fallback = ParseFallback(attrs?["fallback"] as JsonObject),
            ExtensionData = ParseExtensionData(attrs?["extensionData"] as JsonObject)
        };
    }

    private DocumentBlock? FromRegisteredPluginNode(string? nodeType, JsonObject node)
    {
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            return null;
        }

        var registration = _plugins.DocumentBlocks.FirstOrDefault(item =>
            string.Equals(item.Contribution.EditorNodeType, nodeType, StringComparison.Ordinal));
        if (registration?.Contribution.FromEditorNode is not { } mapper)
        {
            return null;
        }

        try
        {
            var original = ParsePluginBlockState(node);
            var block = mapper(node)
                ?? throw new InvalidDataException("The plug-in block mapper returned no content.");
            block.Id = original?.Id ?? block.Id;
            block.PluginId = registration.Owner.Id;
            block.TypeId = registration.Contribution.TypeId;
            block.SchemaVersion = Math.Max(original?.SchemaVersion ?? 1, block.SchemaVersion);
            if (original is not null)
            {
                block.Data = MergeOpaqueData(original.Data, block.Data);
                block.AssetIds = original.AssetIds.Concat(block.AssetIds).Where(id => id != Guid.Empty).Distinct().ToList();
                block.Fallback ??= original.Fallback;
                block.ExtensionData = MergeExtensionData(original.ExtensionData, block.ExtensionData);
            }
            return block;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"Plug-in '{registration.Owner.Id}' could not map editor node '{nodeType}' back to document content.",
                exception);
        }
    }

    private JsonObject ToPluginInlineNode(PluginInlineContent content)
    {
        if (_plugins.TryGetInlineContent(content.PluginId, content.TypeId, out var registered)
            && registered is not null
            && IsSupportedSchema(content.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            && registered.Contribution.ToEditorNode is { } mapper)
        {
            try
            {
                var node = mapper(content)
                    ?? throw new InvalidDataException("The plug-in inline mapper returned no editor node.");
                ValidateMappedNode(node, registered.Contribution.EditorNodeType, registered.Contribution.Id);
                AttachPluginState(node, CreatePluginInlineState(content));
                return node;
            }
            catch (Exception exception)
            {
                _errors?.Report(exception, $"map plug-in inline content '{content.PluginId}:{content.TypeId}' to the editor", notifyUser: false);
            }
        }

        return new JsonObject
        {
            ["type"] = "pluginInline",
            ["attrs"] = new JsonObject
            {
                ["pluginId"] = content.PluginId,
                ["typeId"] = content.TypeId,
                ["schemaVersion"] = content.SchemaVersion,
                ["data"] = content.Data.DeepClone(),
                ["assetIds"] = ToGuidArray(content.AssetIds),
                ["fallback"] = ToFallback(content.Fallback),
                ["extensionData"] = ToExtensionData(content.ExtensionData),
                ["available"] = registered is not null
                    && IsSupportedSchema(content.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            }
        };
    }

    private PluginInlineContent FromPluginInlineNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        return new PluginInlineContent
        {
            PluginId = attrs?["pluginId"]?.GetValue<string>() ?? string.Empty,
            TypeId = attrs?["typeId"]?.GetValue<string>() ?? string.Empty,
            SchemaVersion = Math.Max(1, attrs?["schemaVersion"]?.GetValue<int?>() ?? 1),
            Data = (attrs?["data"] as JsonObject)?.DeepClone() as JsonObject ?? [],
            AssetIds = ParseGuidArray(attrs?["assetIds"] as JsonArray),
            Fallback = ParseFallback(attrs?["fallback"] as JsonObject),
            ExtensionData = ParseExtensionData(attrs?["extensionData"] as JsonObject)
        };
    }

    private bool TryFromRegisteredPluginInline(string? nodeType, JsonObject node, out PluginInlineContent? content)
    {
        content = null;
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            return false;
        }

        var registration = _plugins.InlineContents.FirstOrDefault(item =>
            string.Equals(item.Contribution.EditorNodeType, nodeType, StringComparison.Ordinal));
        if (registration?.Contribution.FromEditorNode is not { } mapper)
        {
            return false;
        }

        try
        {
            var original = ParsePluginInlineState(node);
            content = mapper(node)
                ?? throw new InvalidDataException("The plug-in inline mapper returned no content.");
            content.PluginId = registration.Owner.Id;
            content.TypeId = registration.Contribution.TypeId;
            content.SchemaVersion = Math.Max(original?.SchemaVersion ?? 1, content.SchemaVersion);
            if (original is not null)
            {
                content.Data = MergeOpaqueData(original.Data, content.Data);
                content.AssetIds = original.AssetIds.Concat(content.AssetIds).Where(id => id != Guid.Empty).Distinct().ToList();
                content.Fallback ??= original.Fallback;
                content.ExtensionData = MergeExtensionData(original.ExtensionData, content.ExtensionData);
            }
            return true;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"Plug-in '{registration.Owner.Id}' could not map editor node '{nodeType}' back to inline content.",
                exception);
        }
    }

    private static JsonObject CreatePluginBlockState(PluginBlock block)
        => new()
        {
            ["blockId"] = block.Id.ToString("D"),
            ["pluginId"] = block.PluginId,
            ["typeId"] = block.TypeId,
            ["schemaVersion"] = block.SchemaVersion,
            ["data"] = block.Data.DeepClone(),
            ["assetIds"] = ToGuidArray(block.AssetIds),
            ["fallback"] = ToFallback(block.Fallback),
            ["extensionData"] = ToExtensionData(block.ExtensionData)
        };

    private static JsonObject CreatePluginInlineState(PluginInlineContent content)
        => new()
        {
            ["pluginId"] = content.PluginId,
            ["typeId"] = content.TypeId,
            ["schemaVersion"] = content.SchemaVersion,
            ["data"] = content.Data.DeepClone(),
            ["assetIds"] = ToGuidArray(content.AssetIds),
            ["fallback"] = ToFallback(content.Fallback),
            ["extensionData"] = ToExtensionData(content.ExtensionData)
        };

    private static void AttachPluginState(JsonObject node, JsonObject state)
    {
        if (node["attrs"] is not JsonObject attributes)
        {
            attributes = [];
            node["attrs"] = attributes;
        }
        attributes["merdPluginState"] = state;
    }

    private PluginBlock? ParsePluginBlockState(JsonObject node)
    {
        var state = (node["attrs"] as JsonObject)?["merdPluginState"] as JsonObject;
        if (state is null)
        {
            return null;
        }
        return FromPluginBlockNode(new JsonObject { ["attrs"] = state.DeepClone() });
    }

    private PluginInlineContent? ParsePluginInlineState(JsonObject node)
    {
        var state = (node["attrs"] as JsonObject)?["merdPluginState"] as JsonObject;
        if (state is null)
        {
            return null;
        }
        return FromPluginInlineNode(new JsonObject { ["attrs"] = state.DeepClone() });
    }

    private static JsonObject MergeOpaqueData(JsonObject original, JsonObject updated)
    {
        var result = original.DeepClone() as JsonObject ?? [];
        MergeObject(result, updated);
        return result;
    }

    private static void MergeObject(JsonObject target, JsonObject updates)
    {
        foreach (var (key, value) in updates)
        {
            if (value is JsonObject updateObject && target[key] is JsonObject targetObject)
            {
                MergeObject(targetObject, updateObject);
            }
            else
            {
                target[key] = value?.DeepClone();
            }
        }
    }

    private static Dictionary<string, JsonElement>? MergeExtensionData(
        Dictionary<string, JsonElement>? original,
        Dictionary<string, JsonElement>? updated)
    {
        if ((original is null || original.Count == 0) && (updated is null || updated.Count == 0))
        {
            return null;
        }

        var result = original is null
            ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            : new Dictionary<string, JsonElement>(original, StringComparer.Ordinal);
        if (updated is not null)
        {
            foreach (var (key, value) in updated)
            {
                result[key] = value;
            }
        }
        return result;
    }

    private static void ValidateMappedNode(JsonObject node, string? expectedNodeType, string contributionId)
    {
        var actualNodeType = node["type"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(expectedNodeType)
            || !string.Equals(actualNodeType, expectedNodeType, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Content contribution '{contributionId}' returned editor node '{actualNodeType ?? "<missing>"}' instead of '{expectedNodeType ?? "<missing>"}'.");
        }
    }

    private static bool IsSupportedSchema(int value, int minimum, int maximum)
        => value >= minimum && value <= maximum;

    private static JsonArray ToGuidArray(IEnumerable<Guid> values)
    {
        var result = new JsonArray();
        foreach (var value in values)
        {
            result.Add(value.ToString("D"));
        }
        return result;
    }

    private static List<Guid> ParseGuidArray(JsonArray? values)
        => values?.Select(value => Guid.TryParse(value?.GetValue<string>(), out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList() ?? [];

    private static JsonObject? ToFallback(PluginContentFallback? fallback)
    {
        if (fallback is null)
        {
            return null;
        }

        var result = ToExtensionData(fallback.ExtensionData) ?? [];
        result["label"] = fallback.Label;
        result["plainText"] = fallback.PlainText;
        result["previewAssetId"] = fallback.PreviewAssetId?.ToString("D");
        return result;
    }

    private static JsonObject? ToExtensionData(Dictionary<string, JsonElement>? extensionData)
    {
        if (extensionData is null || extensionData.Count == 0)
        {
            return null;
        }

        var result = new JsonObject();
        foreach (var (key, value) in extensionData)
        {
            result[key] = JsonNode.Parse(value.GetRawText());
        }
        return result;
    }

    private static Dictionary<string, JsonElement>? ParseExtensionData(JsonObject? extensionData)
        => extensionData is null || extensionData.Count == 0
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(extensionData.ToJsonString());

    private static PluginContentFallback? ParseFallback(JsonObject? fallback)
    {
        if (fallback is null)
        {
            return null;
        }

        var extensionData = fallback.DeepClone() as JsonObject ?? [];
        extensionData.Remove("label");
        extensionData.Remove("plainText");
        extensionData.Remove("previewAssetId");
        return new PluginContentFallback
        {
            Label = fallback["label"]?.GetValue<string>() ?? "Plug-in content",
            PlainText = fallback["plainText"]?.GetValue<string>(),
            PreviewAssetId = Guid.TryParse(fallback["previewAssetId"]?.GetValue<string>(), out var id) ? id : null,
            ExtensionData = ParseExtensionData(extensionData)
        };
    }

    private JsonObject ToDefinitionNode(DefinitionBlock definition)
    {
        var content = new JsonArray();
        foreach (var block in definition.Blocks.Where(CanNestInDefinition))
        {
            content.Add(ToNode(block));
        }

        if (content.Count == 0)
        {
            content.Add(ToParagraphNode(ParagraphBlock.FromText(string.Empty)));
        }

        return new JsonObject
        {
            ["type"] = "definitionBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = definition.Id.ToString("D"),
                ["term"] = DocumentDictionaryIndex.NormalizeDisplayTerm(definition.Term)
            },
            ["content"] = content
        };
    }

    private static bool CanNestInDefinition(DocumentBlock block)
        => block is not DefinitionBlock;

    private JsonObject ToParagraphNode(ParagraphBlock paragraph)
    {
        if (paragraph.Role == ParagraphRole.Code)
        {
            return ToCodeBlockNode(paragraph);
        }

        var role = RoleName(paragraph.Role);
        var isHeading = paragraph.Role is ParagraphRole.Title or ParagraphRole.Heading1 or ParagraphRole.Heading2 or ParagraphRole.Heading3;
        var node = new JsonObject
        {
            ["type"] = isHeading ? "heading" : "paragraph",
            ["attrs"] = ParagraphAttributes(paragraph.Id, role, paragraph.Style, isHeading ? HeadingLevel(paragraph.Role) : null)
        };

        var runs = ToInlineContent(paragraph.Runs);
        if (runs.Count != 0)
        {
            node["content"] = runs;
        }
        return node;
    }

    private JsonObject ToCodeBlockNode(ParagraphBlock paragraph)
    {
        var node = new JsonObject
        {
            ["type"] = "codeBlock",
            ["attrs"] = ParagraphAttributes(paragraph.Id, "code", paragraph.Style, null)
        };

        var text = string.Concat(paragraph.Runs.Select(run => run.Text ?? string.Empty))
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        if (text.Length != 0)
        {
            node["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            };
        }

        return node;
    }

    private JsonObject ToListNode(ListBlock list)
    {
        var items = new JsonArray();
        foreach (var item in list.Items)
        {
            var paragraph = new JsonObject
            {
                ["type"] = "paragraph",
                ["attrs"] = ParagraphAttributes(Guid.NewGuid(), "normal", item.Style, null)
            };
            var inline = ToInlineContent(item.Runs);
            if (inline.Count != 0)
            {
                paragraph["content"] = inline;
            }
            items.Add(new JsonObject
            {
                ["type"] = "listItem",
                ["content"] = new JsonArray(paragraph)
            });
        }

        return new JsonObject
        {
            ["type"] = list.Ordered ? "orderedList" : "bulletList",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = list.Id.ToString("D"),
                ["start"] = list.StartIndex
            },
            ["content"] = items
        };
    }

    private static JsonObject ToImageNode(ImageBlock image) => new()
    {
        ["type"] = "merdImage",
        ["attrs"] = new JsonObject
        {
            ["blockId"] = image.Id.ToString("D"),
            ["assetId"] = image.AssetId.ToString("D"),
            ["widthMm"] = image.WidthMm,
            ["heightMm"] = image.HeightMm,
            ["align"] = AlignmentName(image.Alignment),
            ["alt"] = image.AltText,
            ["caption"] = image.Caption,
            ["preserveAspectRatio"] = image.PreserveAspectRatio
        }
    };

    private static JsonObject ParagraphAttributes(Guid id, string role, ParagraphStyle style, int? level)
    {
        var attributes = new JsonObject
        {
            ["blockId"] = id.ToString("D"),
            ["role"] = role,
            ["textAlign"] = ParagraphAlignmentName(style.Alignment),
            ["spaceBeforePt"] = style.SpaceBeforePt,
            ["spaceAfterPt"] = style.SpaceAfterPt,
            ["lineSpacing"] = style.LineSpacing,
            ["firstLineIndentMm"] = style.FirstLineIndentMm,
            ["leftIndentMm"] = style.LeftIndentMm,
            ["rightIndentMm"] = style.RightIndentMm
        };
        if (level is not null)
        {
            attributes["level"] = level.Value;
        }
        return attributes;
    }

    private JsonArray ToInlineContent(IEnumerable<InlineRun> runs)
    {
        var content = new JsonArray();
        foreach (var run in runs)
        {
            if (run.PluginContent is { } pluginContent)
            {
                content.Add(ToPluginInlineNode(pluginContent));
                continue;
            }

            if (run.IsMath)
            {
                content.Add(new JsonObject
                {
                    ["type"] = "inlineMath",
                    ["attrs"] = new JsonObject
                    {
                        ["latex"] = run.MathLatex!.Trim()
                    }
                });
                continue;
            }

            if (string.IsNullOrEmpty(run.Text))
            {
                continue;
            }

            var marks = ToMarks(run.Style);
            var segments = run.Text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');

            for (var index = 0; index < segments.Length; index++)
            {
                if (segments[index].Length != 0)
                {
                    var textNode = new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = segments[index]
                    };
                    if (marks.Count != 0)
                    {
                        textNode["marks"] = marks.DeepClone();
                    }
                    content.Add(textNode);
                }

                if (index < segments.Length - 1)
                {
                    content.Add(new JsonObject { ["type"] = "hardBreak" });
                }
            }
        }
        return content;
    }

    private static JsonArray ToMarks(TextStyle style)
    {
        var marks = new JsonArray();
        if (style.Bold) marks.Add(Mark("bold"));
        if (style.Italic) marks.Add(Mark("italic"));
        if (style.Underline) marks.Add(Mark("underline"));
        if (style.Strikethrough) marks.Add(Mark("strike"));
        if (style.Superscript) marks.Add(Mark("superscript"));
        if (style.Subscript) marks.Add(Mark("subscript"));

        var textStyle = new JsonObject
        {
            ["fontFamily"] = style.FontFamily,
            ["fontSize"] = style.FontSizePt,
            ["color"] = ToCssColor(style.ForegroundHex)
        };
        marks.Add(new JsonObject { ["type"] = "textStyle", ["attrs"] = textStyle });

        if (!string.IsNullOrWhiteSpace(style.HighlightHex))
        {
            marks.Add(new JsonObject
            {
                ["type"] = "highlight",
                ["attrs"] = new JsonObject { ["color"] = ToCssColor(style.HighlightHex!) }
            });
        }
        return marks;
    }

    private static JsonObject Mark(string type) => new() { ["type"] = type };

    private DocumentBlock? FromNode(JsonObject node)
    {
        var type = node["type"]?.GetValue<string>();
        return type switch
        {
            "paragraph" or "heading" => FromParagraphNode(node),
            "bulletList" or "orderedList" => FromListNode(node),
            "merdImage" => FromImageNode(node),
            "mathBlock" => FromMathNode(node),
            "drawingBlock" => FromDrawingNode(node),
            "horizontalRule" => FromRuleNode(node),
            "definitionBlock" => FromDefinitionNode(node),
            "blockquote" => FromBlockquoteNode(node),
            "codeBlock" => FromCodeBlockNode(node),
            "pluginBlock" => FromPluginBlockNode(node),
            _ => FromRegisteredPluginNode(type, node)
        };
    }


    private DefinitionBlock FromDefinitionNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var blocks = new List<DocumentBlock>();
        if (node["content"] is JsonArray content)
        {
            foreach (var child in content.OfType<JsonObject>())
            {
                var block = FromNode(child);
                if (block is not null and not DefinitionBlock)
                {
                    blocks.Add(block);
                }
            }
        }

        return new DefinitionBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            Term = NormalizeDefinitionTerm(attrs?["term"]?.GetValue<string>()),
            Blocks = blocks.Count == 0 ? [ParagraphBlock.FromText(string.Empty)] : blocks
        };
    }

    private static string NormalizeDefinitionTerm(string? value)
    {
        var term = DocumentDictionaryIndex.NormalizeDisplayTerm(value);
        return term.Length == 0 ? "Definition" : term;
    }

    private ParagraphBlock FromParagraphNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var role = ParseRole(attrs?["role"]?.GetValue<string>(), node["type"]?.GetValue<string>(), attrs?["level"]?.GetValue<int?>());
        return new ParagraphBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            Role = role,
            Style = ParseParagraphStyle(attrs),
            Runs = ParseRuns(node["content"] as JsonArray)
        };
    }

    private ListBlock FromListNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var list = new ListBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            Ordered = node["type"]?.GetValue<string>() == "orderedList",
            StartIndex = Math.Max(1, attrs?["start"]?.GetValue<int?>() ?? 1)
        };

        if (node["content"] is JsonArray items)
        {
            foreach (var item in items.OfType<JsonObject>())
            {
                var paragraph = (item["content"] as JsonArray)?.OfType<JsonObject>()
                    .FirstOrDefault(candidate => candidate["type"]?.GetValue<string>() == "paragraph");
                list.Items.Add(new ListItemContent
                {
                    Runs = ParseRuns(paragraph?["content"] as JsonArray),
                    Style = ParseParagraphStyle(paragraph?["attrs"] as JsonObject)
                });
            }
        }
        return list;
    }

    private static ImageBlock FromImageNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        return new ImageBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            AssetId = ParseGuid(attrs?["assetId"]),
            WidthMm = Positive(attrs?["widthMm"]?.GetValue<double?>(), 120),
            HeightMm = Positive(attrs?["heightMm"]?.GetValue<double?>(), 80),
            Alignment = ParseBlockAlignment(attrs?["align"]?.GetValue<string>()),
            AltText = attrs?["alt"]?.GetValue<string>() ?? string.Empty,
            Caption = attrs?["caption"]?.GetValue<string>(),
            PreserveAspectRatio = attrs?["preserveAspectRatio"]?.GetValue<bool?>() ?? true
        };
    }

    private static MathBlock FromMathNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        return new MathBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            Latex = attrs?["latex"]?.GetValue<string>() ?? string.Empty,
            DisplayMode = attrs?["displayMode"]?.GetValue<bool?>() ?? true,
            Alignment = ParseBlockAlignment(attrs?["align"]?.GetValue<string>())
        };
    }

    private static DrawingBlock FromDrawingNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        return new DrawingBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            WidthMm = Positive(attrs?["widthMm"]?.GetValue<double?>(), 150),
            HeightMm = Positive(attrs?["heightMm"]?.GetValue<double?>(), 85),
            Alignment = ParseBlockAlignment(attrs?["align"]?.GetValue<string>()),
            BackgroundHex = ToArgbColor(attrs?["background"]?.GetValue<string>()),
            Strokes = ParseStrokes(attrs?["strokes"] as JsonArray)
        };
    }

    private static HorizontalRuleBlock FromRuleNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        return new HorizontalRuleBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            ThicknessPt = Positive(attrs?["thicknessPt"]?.GetValue<double?>(), 1),
            ColorHex = ToArgbColor(attrs?["color"]?.GetValue<string>())
        };
    }

    private ParagraphBlock FromBlockquoteNode(JsonObject node)
    {
        var nested = (node["content"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
        var paragraph = nested is null ? ParagraphBlock.FromText(string.Empty) : FromParagraphNode(nested);
        paragraph.Role = ParagraphRole.Quote;
        return paragraph;
    }

    private ParagraphBlock FromCodeBlockNode(JsonObject node)
    {
        var paragraph = new ParagraphBlock
        {
            Id = ParseGuid((node["attrs"] as JsonObject)?["blockId"]),
            Role = ParagraphRole.Code,
            Runs = ParseRuns(node["content"] as JsonArray)
        };
        return paragraph;
    }

    private List<InlineRun> ParseRuns(JsonArray? content)
    {
        var runs = new List<InlineRun>();
        if (content is not null)
        {
            foreach (var child in content.OfType<JsonObject>())
            {
                var type = child["type"]?.GetValue<string>();
                if (type == "hardBreak")
                {
                    runs.Add(new InlineRun { Text = Environment.NewLine });
                    continue;
                }
                if (type == "pluginInline")
                {
                    runs.Add(new InlineRun { PluginContent = FromPluginInlineNode(child) });
                    continue;
                }
                if (TryFromRegisteredPluginInline(type, child, out var registeredInline))
                {
                    runs.Add(new InlineRun { PluginContent = registeredInline });
                    continue;
                }
                if (type == "inlineMath")
                {
                    var latex = (child["attrs"] as JsonObject)?["latex"]?.GetValue<string>()?.Trim();
                    if (!string.IsNullOrWhiteSpace(latex))
                    {
                        runs.Add(new InlineRun { MathLatex = latex });
                    }
                    continue;
                }
                if (type != "text")
                {
                    continue;
                }
                runs.Add(new InlineRun
                {
                    Text = child["text"]?.GetValue<string>() ?? string.Empty,
                    Style = ParseTextStyle(child["marks"] as JsonArray)
                });
            }
        }
        if (runs.Count == 0)
        {
            runs.Add(new InlineRun());
        }
        return runs;
    }

    private static TextStyle ParseTextStyle(JsonArray? marks)
    {
        var style = new TextStyle();
        if (marks is null) return style;
        foreach (var mark in marks.OfType<JsonObject>())
        {
            var type = mark["type"]?.GetValue<string>();
            var attrs = mark["attrs"] as JsonObject;
            switch (type)
            {
                case "bold": style.Bold = true; break;
                case "italic": style.Italic = true; break;
                case "underline": style.Underline = true; break;
                case "strike": style.Strikethrough = true; break;
                case "superscript": style.Superscript = true; break;
                case "subscript": style.Subscript = true; break;
                case "textStyle":
                    style.FontFamily = attrs?["fontFamily"]?.GetValue<string>() ?? style.FontFamily;
                    style.FontSizePt = Positive(attrs?["fontSize"]?.GetValue<double?>(), style.FontSizePt);
                    style.ForegroundHex = ToArgbColor(attrs?["color"]?.GetValue<string>());
                    break;
                case "highlight":
                    style.HighlightHex = ToArgbColor(attrs?["color"]?.GetValue<string>());
                    break;
            }
        }
        return style;
    }

    private static ParagraphStyle ParseParagraphStyle(JsonObject? attrs) => new()
    {
        Alignment = ParseParagraphAlignment(attrs?["textAlign"]?.GetValue<string>()),
        SpaceBeforePt = NonNegative(attrs?["spaceBeforePt"]?.GetValue<double?>()),
        SpaceAfterPt = NonNegative(attrs?["spaceAfterPt"]?.GetValue<double?>(), 6),
        LineSpacing = Positive(attrs?["lineSpacing"]?.GetValue<double?>(), 1.15),
        FirstLineIndentMm = attrs?["firstLineIndentMm"]?.GetValue<double?>() ?? 0,
        LeftIndentMm = NonNegative(attrs?["leftIndentMm"]?.GetValue<double?>()),
        RightIndentMm = NonNegative(attrs?["rightIndentMm"]?.GetValue<double?>())
    };

    private static JsonArray ToStrokes(IEnumerable<DrawingStroke> strokes)
    {
        var result = new JsonArray();
        foreach (var stroke in strokes)
        {
            var points = new JsonArray();
            foreach (var point in stroke.Points)
            {
                points.Add(new JsonObject { ["x"] = point.X, ["y"] = point.Y });
            }
            result.Add(new JsonObject
            {
                ["color"] = ToCssColor(stroke.ColorHex),
                ["thicknessMm"] = stroke.ThicknessMm,
                ["points"] = points
            });
        }
        return result;
    }

    private static List<DrawingStroke> ParseStrokes(JsonArray? strokes)
    {
        var result = new List<DrawingStroke>();
        if (strokes is null) return result;
        foreach (var strokeNode in strokes.OfType<JsonObject>())
        {
            var stroke = new DrawingStroke
            {
                ColorHex = ToArgbColor(strokeNode["color"]?.GetValue<string>()),
                ThicknessMm = Positive(strokeNode["thicknessMm"]?.GetValue<double?>(), 0.7)
            };
            if (strokeNode["points"] is JsonArray points)
            {
                foreach (var point in points.OfType<JsonObject>())
                {
                    stroke.Points.Add(new NormalizedPoint(
                        Math.Clamp(point["x"]?.GetValue<double?>() ?? 0, 0, 1),
                        Math.Clamp(point["y"]?.GetValue<double?>() ?? 0, 0, 1)));
                }
            }
            result.Add(stroke);
        }
        return result;
    }

    private static Guid ParseGuid(JsonNode? node)
        => Guid.TryParse(node?.GetValue<string>(), out var value) ? value : Guid.NewGuid();

    private static double Positive(double? value, double fallback) => value is > 0 and < 10000 ? value.Value : fallback;
    private static double NonNegative(double? value, double fallback = 0) => value is >= 0 and < 10000 ? value.Value : fallback;

    private static string RoleName(ParagraphRole role) => role switch
    {
        ParagraphRole.Title => "title",
        ParagraphRole.Heading1 => "heading1",
        ParagraphRole.Heading2 => "heading2",
        ParagraphRole.Heading3 => "heading3",
        ParagraphRole.Quote => "quote",
        ParagraphRole.Code => "code",
        ParagraphRole.Caption => "caption",
        _ => "normal"
    };

    private static ParagraphRole ParseRole(string? role, string? nodeType, int? level) => role?.ToLowerInvariant() switch
    {
        "title" => ParagraphRole.Title,
        "heading1" => ParagraphRole.Heading1,
        "heading2" => ParagraphRole.Heading2,
        "heading3" => ParagraphRole.Heading3,
        "quote" => ParagraphRole.Quote,
        "code" => ParagraphRole.Code,
        "caption" => ParagraphRole.Caption,
        _ when nodeType == "heading" && level == 1 => ParagraphRole.Heading1,
        _ when nodeType == "heading" && level == 2 => ParagraphRole.Heading2,
        _ when nodeType == "heading" && level == 3 => ParagraphRole.Heading3,
        _ => ParagraphRole.Normal
    };

    private static int HeadingLevel(ParagraphRole role) => role switch
    {
        ParagraphRole.Heading2 => 2,
        ParagraphRole.Heading3 => 3,
        _ => 1
    };

    private static string ParagraphAlignmentName(ParagraphAlignment alignment) => alignment switch
    {
        ParagraphAlignment.Center => "center",
        ParagraphAlignment.Right => "right",
        ParagraphAlignment.Justify => "justify",
        _ => "left"
    };

    private static ParagraphAlignment ParseParagraphAlignment(string? alignment) => alignment?.ToLowerInvariant() switch
    {
        "center" => ParagraphAlignment.Center,
        "right" => ParagraphAlignment.Right,
        "justify" => ParagraphAlignment.Justify,
        _ => ParagraphAlignment.Left
    };

    private static string AlignmentName(BlockAlignment alignment) => alignment switch
    {
        BlockAlignment.Left => "left",
        BlockAlignment.Right => "right",
        BlockAlignment.Stretch => "stretch",
        _ => "center"
    };

    private static BlockAlignment ParseBlockAlignment(string? alignment) => alignment?.ToLowerInvariant() switch
    {
        "left" => BlockAlignment.Left,
        "right" => BlockAlignment.Right,
        "stretch" => BlockAlignment.Stretch,
        _ => BlockAlignment.Center
    };

    public static string ToCssColor(string? argb)
    {
        if (string.IsNullOrWhiteSpace(argb)) return "#000000";
        var value = argb.Trim();
        if (value.Length == 9 && value[0] == '#') return "#" + value[3..];
        if (value.Length == 7 && value[0] == '#') return value;
        return "#000000";
    }

    public static string ToArgbColor(string? css)
    {
        if (string.IsNullOrWhiteSpace(css)) return "#FF000000";
        var value = css.Trim();
        if (value.Length == 9 && value[0] == '#') return value.ToUpperInvariant();
        if (value.Length == 7 && value[0] == '#') return ("#FF" + value[1..]).ToUpperInvariant();
        return "#FF000000";
    }
}
