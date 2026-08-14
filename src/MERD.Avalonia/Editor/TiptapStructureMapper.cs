using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using static MERD.Avalonia.Editor.TiptapStyleMapper;

namespace MERD.Avalonia.Editor;

/// <summary>Maps document structure while delegating inline and plug-in content to specialized collaborators.</summary>
internal sealed class TiptapStructureMapper(
    TiptapInlineMapper inline,
    Func<PluginBlock, JsonObject> toPluginBlock,
    Func<string?, JsonObject, DocumentBlock?> fromRegisteredPlugin,
    Func<JsonObject, DocumentBlock> fromPluginBlock)
{
    public JsonObject ToDocument(PageContent page)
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

    public PageContent ApplyDocument(JsonNode? document, PageContent target)
    {
        if (document is not JsonObject root || root["type"]?.GetValue<string>() != "doc")
        {
            throw new InvalidDataException("The editor returned an invalid Tiptap document.");
        }

        if (root["content"] is not JsonArray content)
        {
            throw new InvalidDataException("The editor document has no content array.");
        }

        // A flush after loading or saving can return the exact document that
        // was sent to the editor. Keep the existing immutable instance in
        // that case so the session does not manufacture a dirty revision.
        if (JsonNode.DeepEquals(ToDocument(target), document))
        {
            return target;
        }

        var blocks = new List<DocumentBlock>();
        for (var index = 0; index < content.Count; index++)
        {
            if (content[index] is not JsonObject node)
            {
                throw new InvalidDataException($"Editor block {index + 1} is invalid.");
            }

            var block = FromNode(node);
            if (block is null)
            {
                var type = node["type"]?.GetValue<string>() ?? "<missing>";
                throw new InvalidDataException($"Unsupported editor block type '{type}' at position {index + 1}.");
            }
            blocks.Add(block);
        }

        var updated = blocks.Count == 0 ? [ParagraphBlock.FromText(string.Empty)] : blocks;
        return target with { Blocks = PreserveInlineIdentifiers(target.Blocks, updated) };
    }

    public JsonObject ToNode(DocumentBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block switch
        {
            ParagraphBlock paragraph => ToParagraphNode(paragraph),
            ListBlock list => ToListNode(list),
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
            PluginBlock plugin => toPluginBlock(plugin),
            _ => throw new NotSupportedException($"No plug-in owns MERD block '{block.GetType().Name}'.")
        };
    }

    public DocumentBlock? FromNode(JsonObject node)
    {
        var type = node["type"]?.GetValue<string>();
        var pluginOwned = fromRegisteredPlugin(type, node);
        if (pluginOwned is not null) return pluginOwned;

        return type switch
        {
            "paragraph" or "heading" => FromParagraphNode(node),
            "bulletList" or "orderedList" => FromListNode(node),
            "horizontalRule" => FromRuleNode(node),
            "blockquote" => FromBlockquoteNode(node),
            "pluginBlock" => fromPluginBlock(node),
            _ => null
        };
    }

    private JsonObject ToParagraphNode(ParagraphBlock paragraph)
    {
        var role = RoleName(paragraph.Role);
        var isHeading = paragraph.Role is ParagraphRole.Title or ParagraphRole.Heading1 or ParagraphRole.Heading2 or ParagraphRole.Heading3;
        var node = new JsonObject
        {
            ["type"] = isHeading ? "heading" : "paragraph",
            ["attrs"] = ParagraphAttributes(paragraph.Id, role, paragraph.Style, isHeading ? HeadingLevel(paragraph.Role) : null)
        };

        var runs = inline.ToContent(paragraph.Runs);
        if (runs.Count != 0)
        {
            node["content"] = runs;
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
                ["attrs"] = ParagraphAttributes(item.Id, "normal", item.Style, null)
            };
            var itemContent = inline.ToContent(item.Runs);
            if (itemContent.Count != 0)
            {
                paragraph["content"] = itemContent;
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

    private ParagraphBlock FromParagraphNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        return new ParagraphBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            Role = ParseRole(attrs?["role"]?.GetValue<string>(), node["type"]?.GetValue<string>(), attrs?["level"]?.GetValue<int?>()),
            Style = ParseParagraphStyle(attrs),
            Runs = inline.Parse(node["content"] as JsonArray)
        };
    }

    private ListBlock FromListNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject;
        var result = new List<ListItemContent>();

        if (node["content"] is not JsonArray items)
        {
            throw new InvalidDataException("The editor list has no item array.");
        }

        for (var index = 0; index < items.Count; index++)
        {
            if (items[index] is not JsonObject item
                || item["type"]?.GetValue<string>() != "listItem"
                || item["content"] is not JsonArray itemContent
                || itemContent.Count != 1
                || itemContent[0] is not JsonObject paragraph
                || paragraph["type"]?.GetValue<string>() != "paragraph")
            {
                throw new InvalidDataException($"Editor list item {index + 1} has unsupported content.");
            }
            result.Add(new ListItemContent
            {
                Id = ParseGuid((paragraph["attrs"] as JsonObject)?["blockId"]),
                Runs = inline.Parse(paragraph["content"] as JsonArray),
                Style = ParseParagraphStyle(paragraph["attrs"] as JsonObject)
            });
        }
        return new ListBlock
        {
            Id = ParseGuid(attrs?["blockId"]),
            Ordered = node["type"]?.GetValue<string>() == "orderedList",
            StartIndex = Math.Max(1, attrs?["start"]?.GetValue<int?>() ?? 1),
            Items = result.ToImmutableArray()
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
        return paragraph with { Role = ParagraphRole.Quote };
    }

    private static ImmutableArray<DocumentBlock> PreserveInlineIdentifiers(
        IReadOnlyList<DocumentBlock> previous,
        List<DocumentBlock> updated)
    {
        var previousById = previous.ToDictionary(block => block.Id);
        var result = ImmutableArray.CreateBuilder<DocumentBlock>(updated.Count);
        foreach (var block in updated)
        {
            result.Add(previousById.TryGetValue(block.Id, out var original)
                ? PreserveInlineIdentifiers(original, block)
                : block);
        }
        return result.ToImmutable();
    }

    private static DocumentBlock PreserveInlineIdentifiers(DocumentBlock original, DocumentBlock updated)
    {
        switch (original, updated)
        {
            case (ParagraphBlock oldParagraph, ParagraphBlock newParagraph):
                return newParagraph with { Runs = PreserveRunIdentifiers(oldParagraph.Runs, newParagraph.Runs) };
            case (ListBlock oldList, ListBlock newList):
                var items = newList.Items.Select((item, index) => index < oldList.Items.Length
                    ? item with { Runs = PreserveRunIdentifiers(oldList.Items[index].Runs, item.Runs) }
                    : item).ToImmutableArray();
                return newList with { Items = items };
        }
        return updated;
    }

    private static ImmutableArray<InlineRun> PreserveRunIdentifiers(
        IReadOnlyList<InlineRun> previous,
        IReadOnlyList<InlineRun> updated)
        => updated.Select((run, index) => index < previous.Count ? run with { Id = previous[index].Id } : run)
            .ToImmutableArray();

    private static Guid ParseGuid(JsonNode? node)
    {
        if (Guid.TryParse(node?.GetValue<string>(), out var value) && value != Guid.Empty)
        {
            return value;
        }
        throw new InvalidDataException("The editor content has an invalid identifier.");
    }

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
}
