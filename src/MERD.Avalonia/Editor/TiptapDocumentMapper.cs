
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Immutable;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using static MERD.Avalonia.Editor.TiptapStyleMapper;

namespace MERD.Avalonia.Editor;

/// <summary>
/// Converts the platform-neutral MERD document model to and from Tiptap JSON.
/// No Avalonia or WebView types cross this boundary.
/// </summary>
public sealed partial class TiptapDocumentMapper : IMerdEditorMappingContext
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
        return new JsonObject
        {
            ["pageId"] = page.Id.ToString("D"),
            ["document"] = ToTiptapDocument(page),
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

    public PageContent ApplyTiptapDocument(JsonNode? document, PageContent target)
    {
        if (document is not JsonObject root || root["type"]?.GetValue<string>() != "doc")
        {
            throw new InvalidDataException("The editor returned an invalid Tiptap document.");
        }

        if (root["content"] is not JsonArray content)
        {
            throw new InvalidDataException("The editor document has no content array.");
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
        var preserved = PreserveInlineIdentifiers(target.Blocks, updated);
        return target with { Blocks = preserved };
    }

    private static ImmutableArray<DocumentBlock> PreserveInlineIdentifiers(
        IReadOnlyList<DocumentBlock> previous,
        IReadOnlyList<DocumentBlock> updated)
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
    {
        return updated.Select((run, index) => index < previous.Count ? run with { Id = previous[index].Id } : run)
            .ToImmutableArray();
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
            PluginBlock plugin => ToPluginBlockNode(plugin),
            _ => throw new NotSupportedException($"No plug-in owns MERD block '{block.GetType().Name}'.")
        };
    }

    JsonObject IMerdEditorMappingContext.ToEditorNode(DocumentBlock block) => ToNode(block);

    private JsonObject ToParagraphNode(ParagraphBlock paragraph)
    {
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

    public DocumentBlock? FromNode(JsonObject node)
    {
        var type = node["type"]?.GetValue<string>();
        var pluginOwned = FromRegisteredPluginNode(type, node);
        if (pluginOwned is not null) return pluginOwned;

        return type switch
        {
            "paragraph" or "heading" => FromParagraphNode(node),
            "bulletList" or "orderedList" => FromListNode(node),
            "horizontalRule" => FromRuleNode(node),
            "blockquote" => FromBlockquoteNode(node),
            "pluginBlock" => FromPluginBlockNode(node),
            _ => null
        };
    }

    DocumentBlock? IMerdEditorMappingContext.FromEditorNode(JsonObject node) => FromNode(node);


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
                Runs = ParseRuns(paragraph["content"] as JsonArray),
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

    private ImmutableArray<InlineRun> ParseRuns(JsonArray? content)
    {
        var runs = new List<InlineRun>();
        if (content is not null)
        {
            for (var index = 0; index < content.Count; index++)
            {
                if (content[index] is not JsonObject child)
                {
                    throw new InvalidDataException($"Editor inline node {index + 1} is invalid.");
                }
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
                    runs.Add(registeredInline!);
                    continue;
                }
                if (type != "text")
                {
                    throw new InvalidDataException($"Unsupported editor inline type '{type ?? "<missing>"}' at position {index + 1}.");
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
        return runs.ToImmutableArray();
    }

    private static Guid ParseGuid(JsonNode? node)
    {
        if (Guid.TryParse(node?.GetValue<string>(), out var value) && value != Guid.Empty)
        {
            return value;
        }
        throw new InvalidDataException("The editor content has an invalid identifier.");
    }

    private static string RequiredString(JsonNode? node, string name)
    {
        var value = node?.GetValue<string>();
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidDataException($"The editor content has no {name}.");
    }

    private static int PositiveInteger(JsonNode? node, string name)
    {
        var value = node?.GetValue<int?>();
        return value is > 0
            ? value.Value
            : throw new InvalidDataException($"The editor content has an invalid {name}.");
    }

    private static JsonObject RequiredObject(JsonNode? node, string name)
        => node is JsonObject value
            ? value.DeepClone().AsObject()
            : throw new InvalidDataException($"The editor content has invalid {name}.");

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

