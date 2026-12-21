using System.Text.Json.Nodes;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Dictionary;

/// <summary>
/// Maps Dictionary-owned nested block JSON to and from the neutral Tiptap JSON contract.
/// The plugin deliberately does not reference tndrft.Domain.
/// </summary>
internal static class DictionaryDefinitionMapping
{
    public static PluginPayload ToEditor(PluginContentValue content)
    {
        var editorBlocks = new JsonArray();
        foreach (var block in content.Data["blocks"]?.AsArray() ?? [])
        {
            if (block is JsonObject value) editorBlocks.Add(ToEditorBlock(value));
        }
        if (editorBlocks.Count == 0) editorBlocks.Add(Paragraph());

        return PluginPayload.FromJsonObject(new JsonObject
        {
            ["type"] = "definitionBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = content.Id == Guid.Empty ? Guid.NewGuid().ToString("D") : content.Id.ToString("D"),
                ["term"] = content.Data["term"]?.GetValue<string>() ?? content.RecoveryRepresentation?.Label ?? "Definition"
            },
            ["content"] = editorBlocks
        });
    }

    public static PluginContentValue FromEditor(PluginPayload editorNode)
    {
        var node = editorNode.ToJsonObject();
        var attrs = node["attrs"] as JsonObject;
        var blocks = new JsonArray();
        foreach (var child in node["content"]?.AsArray() ?? [])
        {
            if (child is JsonObject value) blocks.Add(ToCanonicalBlock(value));
        }
        if (blocks.Count == 0) blocks.Add(CanonicalParagraph());

        var term = attrs?["term"]?.GetValue<string>()?.Trim();
        if (string.IsNullOrWhiteSpace(term)) term = "Definition";
        return new PluginContentValue(
            Guid.TryParse(attrs?["blockId"]?.GetValue<string>(), out var id) ? id : Guid.Empty,
            PluginPayload.FromJsonObject(new JsonObject { ["term"] = term, ["blocks"] = blocks }),
            [],
            new PluginRecoveryPresentation(term, ExtractText(blocks)));
    }

    private static JsonObject ToEditorBlock(JsonObject source)
        => NormalizeType(source["type"]?.GetValue<string>() ?? source["kind"]?.GetValue<string>()) switch
        {
            "list" => ToEditorList(source),
            "horizontalrule" or "rule" => new JsonObject
            {
                ["type"] = "horizontalRule",
                ["attrs"] = new JsonObject
                {
                    ["blockId"] = Id(source), ["thicknessPt"] = Number(source["thicknessPt"], 1),
                    ["color"] = source["colorHex"]?.GetValue<string>() ?? "#000000"
                }
            },
            "plugin" => ToEditorPluginBlock(source),
            _ => ToEditorParagraph(source)
        };

    private static JsonObject ToEditorParagraph(JsonObject source)
    {
        var role = (source["role"]?.GetValue<string>() ?? "normal").ToLowerInvariant();
        var nodeType = role switch
        {
            "title" or "heading1" or "heading2" or "heading3" => "heading",
            "quote" => "blockquote",
            _ => "paragraph"
        };
        var attrs = ParagraphAttributes(source, role);
        if (nodeType == "heading") attrs["level"] = role switch { "heading2" => 2, "heading3" => 3, _ => 1 };
        var paragraph = new JsonObject { ["type"] = nodeType, ["attrs"] = attrs };
        var content = ToEditorRuns(source["runs"]?.AsArray());
        if (content.Count != 0) paragraph["content"] = content;
        return nodeType == "blockquote"
            ? new JsonObject { ["type"] = "blockquote", ["content"] = new JsonArray(paragraph) }
            : paragraph;
    }

    private static JsonObject ToEditorList(JsonObject source)
    {
        var items = new JsonArray();
        foreach (var item in source["items"]?.AsArray() ?? [])
        {
            if (item is not JsonObject value) continue;
            var paragraph = new JsonObject { ["type"] = "paragraph", ["attrs"] = ParagraphAttributes(value, "normal") };
            var content = ToEditorRuns(value["runs"]?.AsArray());
            if (content.Count != 0) paragraph["content"] = content;
            items.Add(new JsonObject { ["type"] = "listItem", ["content"] = new JsonArray(paragraph) });
        }
        if (items.Count == 0)
        {
            items.Add(new JsonObject
            {
                ["type"] = "listItem",
                ["content"] = new JsonArray(Paragraph())
            });
        }
        return new JsonObject
        {
            ["type"] = source["ordered"]?.GetValue<bool>() == true ? "orderedList" : "bulletList",
            ["attrs"] = new JsonObject { ["blockId"] = Id(source), ["start"] = Integer(source["startIndex"], 1) },
            ["content"] = items
        };
    }

    private static JsonObject ToEditorPluginBlock(JsonObject source)
        => new()
        {
            ["type"] = "pluginBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = Id(source),
                ["pluginId"] = source["pluginId"]?.GetValue<string>() ?? "unknown.plugin",
                ["typeId"] = source["typeId"]?.GetValue<string>() ?? "unknown",
                ["schemaVersion"] = Integer(source["schemaVersion"], 1),
                ["data"] = (source["data"] as JsonObject)?.DeepClone() ?? new JsonObject(),
                ["assetIds"] = (source["assetIds"] as JsonArray)?.DeepClone() ?? new JsonArray(),
                ["fallback"] = (source["fallback"] as JsonObject)?.DeepClone(),
                ["extensionData"] = (source["extensionData"] as JsonObject)?.DeepClone()
            }
        };

    private static JsonArray ToEditorRuns(JsonArray? source)
    {
        var result = new JsonArray();
        foreach (var item in source ?? [])
        {
            if (item is not JsonObject run) continue;
            if (run["pluginContent"] is JsonObject plugin)
            {
                result.Add(new JsonObject
                {
                    ["type"] = "pluginInline",
                    ["attrs"] = new JsonObject
                    {
                        ["pluginId"] = plugin["pluginId"]?.GetValue<string>() ?? "unknown.plugin",
                        ["typeId"] = plugin["typeId"]?.GetValue<string>() ?? "unknown",
                        ["schemaVersion"] = Integer(plugin["schemaVersion"], 1),
                        ["data"] = (plugin["data"] as JsonObject)?.DeepClone() ?? new JsonObject(),
                        ["assetIds"] = (plugin["assetIds"] as JsonArray)?.DeepClone() ?? new JsonArray(),
                        ["fallback"] = (plugin["fallback"] as JsonObject)?.DeepClone(),
                        ["extensionData"] = (plugin["extensionData"] as JsonObject)?.DeepClone()
                    }
                });
                continue;
            }
            var text = run["text"]?.GetValue<string>() ?? string.Empty;
            if (text.Length == 0) continue;
            var textNode = new JsonObject { ["type"] = "text", ["text"] = text };
            var marks = ToEditorMarks(run["style"] as JsonObject, run["marks"] as JsonArray);
            if (marks.Count != 0) textNode["marks"] = marks;
            result.Add(textNode);
        }
        return result;
    }

    private static JsonArray ToEditorMarks(JsonObject? style, JsonArray? annotations)
    {
        var result = new JsonArray();
        if (style?["bold"]?.GetValue<bool>() == true) result.Add(Mark("bold"));
        if (style?["italic"]?.GetValue<bool>() == true) result.Add(Mark("italic"));
        if (style?["underline"]?.GetValue<bool>() == true) result.Add(Mark("underline"));
        if (style?["strikethrough"]?.GetValue<bool>() == true) result.Add(Mark("strike"));
        if (style?["code"]?.GetValue<bool>() == true) result.Add(Mark("code"));
        if (style?["superscript"]?.GetValue<bool>() == true) result.Add(Mark("superscript"));
        if (style?["subscript"]?.GetValue<bool>() == true) result.Add(Mark("subscript"));
        result.Add(new JsonObject
        {
            ["type"] = "textStyle",
            ["attrs"] = new JsonObject
            {
                ["fontFamily"] = style?["fontFamily"]?.GetValue<string>() ?? "Segoe UI",
                ["fontSize"] = Number(style?["fontSizePt"], 11),
                ["color"] = ToCssColor(style?["foregroundHex"]?.GetValue<string>())
            }
        });
        if (style?["highlightHex"]?.GetValue<string>() is { Length: > 0 } highlight)
            result.Add(new JsonObject { ["type"] = "highlight", ["attrs"] = new JsonObject { ["color"] = ToCssColor(highlight) } });
        foreach (var item in annotations ?? [])
        {
            if (item is not JsonObject annotation) continue;
            result.Add(new JsonObject
            {
                ["type"] = "pluginMark",
                ["attrs"] = new JsonObject
                {
                    ["annotationId"] = annotation["id"]?.GetValue<string>(),
                    ["pluginId"] = annotation["pluginId"]?.GetValue<string>(),
                    ["typeId"] = annotation["typeId"]?.GetValue<string>(),
                    ["schemaVersion"] = Integer(annotation["schemaVersion"], 1),
                    ["data"] = (annotation["data"] as JsonObject)?.DeepClone() ?? new JsonObject()
                }
            });
        }
        return result;
    }

    private static JsonObject ToCanonicalBlock(JsonObject source)
        => NormalizeType(source["type"]?.GetValue<string>()) switch
        {
            "orderedlist" or "bulletlist" => ToCanonicalList(source),
            "horizontalrule" => new JsonObject
            {
                ["type"] = "horizontalRule", ["id"] = Id(source["attrs"] as JsonObject),
                ["thicknessPt"] = Number(source["attrs"]?["thicknessPt"], 1),
                ["colorHex"] = source["attrs"]?["color"]?.GetValue<string>() ?? "#FF000000"
            },
            "pluginblock" => ToCanonicalPluginBlock(source),
            _ => ToCanonicalParagraph(source)
        };

    private static JsonObject ToCanonicalParagraph(JsonObject source)
    {
        var attrs = source["attrs"] as JsonObject;
        var role = source["type"]?.GetValue<string>() == "blockquote"
            ? "Quote" : attrs?["role"]?.GetValue<string>() ?? "Normal";
        var paragraph = source["type"]?.GetValue<string>() == "blockquote"
            ? source["content"]?.AsArray().FirstOrDefault() as JsonObject : source;
        var paragraphAttrs = paragraph?["attrs"] as JsonObject ?? attrs;
        return new JsonObject
        {
            ["type"] = "paragraph", ["id"] = Id(paragraphAttrs), ["role"] = role,
            ["style"] = CanonicalParagraphStyle(paragraphAttrs),
            ["runs"] = ToCanonicalRuns(paragraph?["content"]?.AsArray() ?? source["content"]?.AsArray())
        };
    }

    private static JsonObject ToCanonicalList(JsonObject source)
    {
        var attrs = source["attrs"] as JsonObject;
        var items = new JsonArray();
        foreach (var item in source["content"]?.AsArray() ?? [])
        {
            if (item is not JsonObject listItem || listItem["content"]?.AsArray().FirstOrDefault() is not JsonObject paragraph) continue;
            var paragraphAttrs = paragraph["attrs"] as JsonObject;
            items.Add(new JsonObject
            {
                ["id"] = Id(paragraphAttrs), ["style"] = CanonicalParagraphStyle(paragraphAttrs),
                ["runs"] = ToCanonicalRuns(paragraph["content"]?.AsArray())
            });
        }
        return new JsonObject
        {
            ["type"] = "list", ["id"] = Id(attrs),
            ["ordered"] = source["type"]?.GetValue<string>() == "orderedList",
            ["startIndex"] = Integer(attrs?["start"], 1), ["items"] = items
        };
    }

    private static JsonObject ToCanonicalPluginBlock(JsonObject source)
    {
        var attrs = source["attrs"] as JsonObject ?? [];
        return new JsonObject
        {
            ["type"] = "plugin", ["id"] = Id(attrs),
            ["pluginId"] = attrs["pluginId"]?.GetValue<string>() ?? "unknown.plugin",
            ["typeId"] = attrs["typeId"]?.GetValue<string>() ?? "unknown",
            ["schemaVersion"] = Integer(attrs["schemaVersion"], 1),
            ["data"] = (attrs["data"] as JsonObject)?.DeepClone() ?? new JsonObject(),
            ["assetIds"] = (attrs["assetIds"] as JsonArray)?.DeepClone() ?? new JsonArray(),
            ["fallback"] = (attrs["fallback"] as JsonObject)?.DeepClone(),
            ["extensionData"] = (attrs["extensionData"] as JsonObject)?.DeepClone()
        };
    }

    private static JsonArray ToCanonicalRuns(JsonArray? source)
    {
        var result = new JsonArray();
        foreach (var item in source ?? [])
        {
            if (item is not JsonObject node) continue;
            var type = node["type"]?.GetValue<string>();
            if (type == "hardBreak")
            {
                result.Add(new JsonObject { ["id"] = Guid.NewGuid().ToString("D"), ["text"] = "\n", ["style"] = new JsonObject() });
                continue;
            }
            if (type == "pluginInline")
            {
                var attrs = node["attrs"] as JsonObject ?? [];
                result.Add(new JsonObject
                {
                    ["id"] = Guid.NewGuid().ToString("D"), ["text"] = string.Empty, ["style"] = new JsonObject(),
                    ["pluginContent"] = new JsonObject
                    {
                        ["pluginId"] = attrs["pluginId"]?.GetValue<string>() ?? "unknown.plugin",
                        ["typeId"] = attrs["typeId"]?.GetValue<string>() ?? "unknown",
                        ["schemaVersion"] = Integer(attrs["schemaVersion"], 1),
                        ["data"] = (attrs["data"] as JsonObject)?.DeepClone() ?? new JsonObject(),
                        ["assetIds"] = (attrs["assetIds"] as JsonArray)?.DeepClone() ?? new JsonArray(),
                        ["fallback"] = (attrs["fallback"] as JsonObject)?.DeepClone(),
                        ["extensionData"] = (attrs["extensionData"] as JsonObject)?.DeepClone()
                    }
                });
                continue;
            }
            if (type != "text") continue;
            result.Add(new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString("D"), ["text"] = node["text"]?.GetValue<string>() ?? string.Empty,
                ["style"] = CanonicalTextStyle(node["marks"] as JsonArray),
                ["marks"] = CanonicalPluginMarks(node["marks"] as JsonArray)
            });
        }
        return result;
    }

    private static JsonObject CanonicalParagraphStyle(JsonObject? attrs)
        => new()
        {
            ["alignment"] = (attrs?["textAlign"]?.GetValue<string>() ?? "left") switch
            {
                "center" => "Center", "right" => "Right", "justify" => "Justify", _ => "Left"
            },
            ["spaceBeforePt"] = Number(attrs?["spaceBeforePt"], 0), ["spaceAfterPt"] = Number(attrs?["spaceAfterPt"], 6),
            ["lineSpacing"] = Number(attrs?["lineSpacing"], 1.15), ["firstLineIndentMm"] = Number(attrs?["firstLineIndentMm"], 0),
            ["leftIndentMm"] = Number(attrs?["leftIndentMm"], 0), ["rightIndentMm"] = Number(attrs?["rightIndentMm"], 0)
        };

    private static JsonObject CanonicalTextStyle(JsonArray? marks)
    {
        var style = new JsonObject
        {
            ["fontFamily"] = "Segoe UI", ["fontSizePt"] = 11, ["foregroundHex"] = "#FF000000",
            ["bold"] = false, ["italic"] = false, ["underline"] = false, ["strikethrough"] = false,
            ["code"] = false, ["superscript"] = false, ["subscript"] = false
        };
        foreach (var item in marks ?? [])
        {
            if (item is not JsonObject mark) continue;
            switch (mark["type"]?.GetValue<string>())
            {
                case "bold": style["bold"] = true; break;
                case "italic": style["italic"] = true; break;
                case "underline": style["underline"] = true; break;
                case "strike": style["strikethrough"] = true; break;
                case "code": style["code"] = true; break;
                case "superscript": style["superscript"] = true; break;
                case "subscript": style["subscript"] = true; break;
                case "textStyle":
                    var attrs = mark["attrs"] as JsonObject;
                    style["fontFamily"] = attrs?["fontFamily"]?.GetValue<string>() ?? "Segoe UI";
                    style["fontSizePt"] = Number(attrs?["fontSize"], 11);
                    style["foregroundHex"] = ToArgbColor(attrs?["color"]?.GetValue<string>());
                    break;
                case "highlight": style["highlightHex"] = ToArgbColor((mark["attrs"] as JsonObject)?["color"]?.GetValue<string>()); break;
            }
        }
        return style;
    }

    private static JsonArray CanonicalPluginMarks(JsonArray? marks)
    {
        var result = new JsonArray();
        foreach (var item in marks ?? [])
        {
            if (item is not JsonObject mark || mark["type"]?.GetValue<string>() != "pluginMark") continue;
            var attrs = mark["attrs"] as JsonObject ?? [];
            result.Add(new JsonObject
            {
                ["id"] = attrs["annotationId"]?.GetValue<string>(), ["pluginId"] = attrs["pluginId"]?.GetValue<string>(),
                ["typeId"] = attrs["typeId"]?.GetValue<string>(), ["schemaVersion"] = Integer(attrs["schemaVersion"], 1),
                ["data"] = (attrs["data"] as JsonObject)?.DeepClone() ?? new JsonObject()
            });
        }
        return result;
    }

    private static string ExtractText(JsonArray blocks)
    {
        var values = new List<string>();
        foreach (var block in blocks.OfType<JsonObject>()) CollectText(block, values);
        return string.Join(" ", values.Where(value => value.Length != 0));
    }

    private static void CollectText(JsonNode? node, List<string> values)
    {
        if (node is JsonObject obj)
        {
            foreach (var (key, value) in obj)
            {
                if (key == "text" && value is JsonValue text && text.TryGetValue<string>(out var result)) values.Add(result.Trim());
                else CollectText(value, values);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var value in array) CollectText(value, values);
        }
    }

    private static JsonObject Paragraph()
        => new() { ["type"] = "paragraph", ["attrs"] = new JsonObject { ["blockId"] = Guid.NewGuid().ToString("D"), ["role"] = "normal", ["textAlign"] = "left" } };

    private static JsonObject CanonicalParagraph()
        => new() { ["type"] = "paragraph", ["id"] = Guid.NewGuid().ToString("D"), ["role"] = "Normal", ["style"] = new JsonObject(), ["runs"] = new JsonArray(new JsonObject { ["id"] = Guid.NewGuid().ToString("D"), ["text"] = string.Empty, ["style"] = new JsonObject() }) };

    private static JsonObject ParagraphAttributes(JsonObject source, string role)
        => new()
        {
            ["blockId"] = Id(source), ["role"] = role,
            ["textAlign"] = (source["style"]?["alignment"]?.GetValue<string>() ?? "left").ToLowerInvariant(),
            ["spaceBeforePt"] = Number(source["style"]?["spaceBeforePt"], 0), ["spaceAfterPt"] = Number(source["style"]?["spaceAfterPt"], 6),
            ["lineSpacing"] = Number(source["style"]?["lineSpacing"], 1.15), ["firstLineIndentMm"] = Number(source["style"]?["firstLineIndentMm"], 0),
            ["leftIndentMm"] = Number(source["style"]?["leftIndentMm"], 0), ["rightIndentMm"] = Number(source["style"]?["rightIndentMm"], 0)
        };

    private static JsonObject Mark(string type) => new() { ["type"] = type };

    private static string Id(JsonObject? source)
        => Guid.TryParse(source?["id"]?.GetValue<string>() ?? source?["blockId"]?.GetValue<string>(), out var id) && id != Guid.Empty ? id.ToString("D") : Guid.NewGuid().ToString("D");

    private static int Integer(JsonNode? node, int fallback)
        => node?.GetValue<int?>() is { } value && value > 0 ? value : fallback;

    private static double Number(JsonNode? node, double fallback)
        => node?.GetValue<double?>() is { } value && double.IsFinite(value) ? value : fallback;

    private static string NormalizeType(string? value) => (value ?? "paragraph").Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static string ToCssColor(string? value) => value is { Length: 9 } && value[0] == '#' ? "#" + value[3..] : value is { Length: 7 } ? value : "#000000";
    private static string ToArgbColor(string? value) => value is { Length: 7 } && value[0] == '#' ? "#FF" + value[1..] : value is { Length: 9 } ? value : "#FF000000";
}
