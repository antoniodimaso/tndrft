using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;

namespace MERD.Avalonia.Editor;

/// <summary>
/// Converts the platform-neutral MERD document model to and from Tiptap JSON.
/// No Avalonia or WebView types cross this boundary.
/// </summary>
public static class TiptapDocumentMapper
{
    public static JsonObject CreateLoadPayload(PageContent page, MerdProject project)
    {
        var assets = new JsonObject();
        foreach (var asset in project.Assets.Values)
        {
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

    public static JsonObject CreateImagePayload(ImageBlock image, MerdProject project)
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

    public static JsonObject ToTiptapDocument(PageContent page)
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

    public static void ApplyTiptapDocument(JsonNode? document, PageContent target)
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

    public static JsonObject ToNode(DocumentBlock block) => block switch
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
        _ => throw new NotSupportedException($"Unsupported MERD block: {block.GetType().Name}")
    };


    private static JsonObject ToDefinitionNode(DefinitionBlock definition)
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

    private static JsonObject ToParagraphNode(ParagraphBlock paragraph)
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

    private static JsonObject ToCodeBlockNode(ParagraphBlock paragraph)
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

    private static JsonObject ToListNode(ListBlock list)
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

    private static JsonArray ToInlineContent(IEnumerable<InlineRun> runs)
    {
        var content = new JsonArray();
        foreach (var run in runs)
        {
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

    private static DocumentBlock? FromNode(JsonObject node)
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
            _ => null
        };
    }


    private static DefinitionBlock FromDefinitionNode(JsonObject node)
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

    private static ParagraphBlock FromParagraphNode(JsonObject node)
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

    private static ListBlock FromListNode(JsonObject node)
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

    private static ParagraphBlock FromBlockquoteNode(JsonObject node)
    {
        var nested = (node["content"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
        var paragraph = nested is null ? ParagraphBlock.FromText(string.Empty) : FromParagraphNode(nested);
        paragraph.Role = ParagraphRole.Quote;
        return paragraph;
    }

    private static ParagraphBlock FromCodeBlockNode(JsonObject node)
    {
        var paragraph = new ParagraphBlock
        {
            Id = ParseGuid((node["attrs"] as JsonObject)?["blockId"]),
            Role = ParagraphRole.Code,
            Runs = ParseRuns(node["content"] as JsonArray)
        };
        return paragraph;
    }

    private static List<InlineRun> ParseRuns(JsonArray? content)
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
