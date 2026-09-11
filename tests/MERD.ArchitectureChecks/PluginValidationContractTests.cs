using MERD.Plugin.SDK;
using MERD.Plugin.Code;
using MERD.Plugin.Dictionary;
using MERD.Plugin.Math;
using MERD.Plugin.Media;
using MERD.Plugin.Hyperlinks;
using MERD.Plugin.Navigation;
using MERD.Plugin.Lectern;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class PluginValidationContractTests
{
    [Fact]
    public void ContentAndAnnotationContributionsExposeTypedValidators()
    {
        Assert.NotNull(typeof(PluginContentContribution).GetProperty("Validate"));
        Assert.NotNull(typeof(PluginInlineMarkContribution).GetProperty("Validate"));
        Assert.Equal(
            typeof(PluginStateValidator),
            Nullable.GetUnderlyingType(typeof(PluginStateContribution).GetProperty("Validate")!.PropertyType)
            ?? typeof(PluginStateContribution).GetProperty("Validate")!.PropertyType);
    }

    [Fact]
    public void MathCodeAndDictionaryRejectInvalidTypedContent()
    {
        var registry = new CapturingRegistry();
        new MathPlugin().RegisterContributions(registry);
        new CodePlugin().RegisterContributions(registry);
        new DictionaryPlugin().RegisterContributions(registry);

        var invalidMath = Value(new JsonObject { ["latex"] = "" });
        var invalidCode = Value(new JsonObject { ["text"] = "x", ["style"] = new JsonObject { ["lineSpacing"] = 0 } });
        var invalidDictionary = Value(new JsonObject { ["term"] = "  term  ", ["blocks"] = new JsonArray() });

        Assert.False(registry.Blocks.Single(item => item.TypeId == "formula").Validate!(invalidMath).IsValid);
        Assert.False(registry.Inline.Single().Validate!(invalidMath).IsValid);
        Assert.False(registry.Blocks.Single(item => item.TypeId == "code").Validate!(invalidCode).IsValid);
        Assert.False(registry.Blocks.Single(item => item.TypeId == "definition").Validate!(invalidDictionary).IsValid);

        Assert.True(registry.Blocks.Single(item => item.TypeId == "formula").Validate!(
            Value(new JsonObject
            {
                ["latex"] = "x^2",
                ["displayMode"] = true,
                ["alignment"] = "center",
                ["caption"] = null
            })).IsValid);
        Assert.True(registry.Inline.Single().Validate!(
            Value(new JsonObject { ["latex"] = "x" })).IsValid);
        Assert.True(registry.Blocks.Single(item => item.TypeId == "code").Validate!(
            Value(new JsonObject { ["text"] = "return 0;", ["style"] = new JsonObject() })).IsValid);
        Assert.True(registry.Blocks.Single(item => item.TypeId == "definition").Validate!(
            Value(new JsonObject
            {
                ["term"] = "Term",
                ["blocks"] = new JsonArray(new JsonObject { ["type"] = "paragraph" })
            })).IsValid);
    }

    [Fact]
    public void DictionaryCanonicalNestedBlocksRemainVisibleInTheEditor()
    {
        var registry = new CapturingRegistry();
        new DictionaryPlugin().RegisterContributions(registry);
        var definition = registry.Blocks.Single(item => item.TypeId == "definition");
        var source = Value(new JsonObject
        {
            ["term"] = "Theorem",
            ["blocks"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "paragraph",
                    ["id"] = Guid.NewGuid().ToString("D"),
                    ["runs"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["id"] = Guid.NewGuid().ToString("D"),
                            ["text"] = "The original definition remains available.",
                            ["style"] = new JsonObject { ["bold"] = true }
                        }
                    }
                }
            }
        });

        var editor = definition.ToEditorNode(source).ToJsonObject();
        var paragraph = Assert.IsType<JsonObject>(Assert.IsType<JsonArray>(editor["content"])[0]);
        var text = Assert.IsType<JsonObject>(Assert.IsType<JsonArray>(paragraph["content"])[0]);
        Assert.Equal("definitionBlock", editor["type"]?.GetValue<string>());
        Assert.Equal("paragraph", paragraph["type"]?.GetValue<string>());
        Assert.Equal("The original definition remains available.", text["text"]?.GetValue<string>());

        var restored = definition.FromEditorNode(PluginPayload.FromJsonObject(editor));
        var restoredBlock = Assert.IsType<JsonArray>(restored.Data.ToJsonObject()["blocks"])[0];
        Assert.Equal(
            "The original definition remains available.",
            restoredBlock?["runs"]?[0]?["text"]?.GetValue<string>());
    }

    [Fact]
    public void MediaEnforcesStrokePerStrokeAndAggregatePointLimits()
    {
        var registry = new CapturingRegistry();
        new CanvasPlugin().RegisterContributions(registry);
        var canvas = registry.Blocks.Single(item => item.TypeId == "canvas");

        var tooManyStrokes = Enumerable.Range(0, 4_097)
            .Select(_ => ValidStroke(1))
            .ToArray();
        var tooManyPointsInStroke = new[] { ValidStroke(16_385) };
        var tooManyPointsOverall = Enumerable.Range(0, 5)
            .Select(_ => ValidStroke(13_108))
            .ToArray();

        Assert.Contains("4096", string.Join(' ', canvas.Validate!(Canvas(tooManyStrokes)).Issues));
        Assert.Contains("16384", string.Join(' ', canvas.Validate!(Canvas(tooManyPointsInStroke)).Issues));
        Assert.Contains("65536", string.Join(' ', canvas.Validate!(Canvas(tooManyPointsOverall)).Issues));
        Assert.True(canvas.Validate!(Canvas(ValidStroke(1))).IsValid);
    }

    [Fact]
    public void HyperlinkPayloadsAreTypedAndRegisteredAsInlineMarks()
    {
        var registry = new CapturingRegistry();
        new HyperlinksPlugin().RegisterContributions(registry);

        var pageId = Guid.NewGuid();
        var anchorId = Guid.NewGuid();
        Assert.True(HyperlinkPayload.Validate(Value(HyperlinkPayload.LinkToPage(pageId).ToJsonObject())).IsValid);
        Assert.True(HyperlinkPayload.Validate(Value(HyperlinkPayload.LinkToUrl("not-blocked://example" ).ToJsonObject())).IsValid);
        Assert.True(HyperlinkPayload.Validate(Value(HyperlinkPayload.Anchor(anchorId, "  theorem   one ").ToJsonObject())).IsValid);
        Assert.False(HyperlinkPayload.Validate(Value(new JsonObject
        {
            ["kind"] = "link", ["target"] = "page", ["pageNodeId"] = Guid.Empty.ToString("D")
        })).IsValid);

        var contribution = Assert.Single(registry.InlineMarks);
        Assert.Equal(HyperlinkPayload.TypeId, contribution.TypeId);
        Assert.Equal(HyperlinkPayload.CurrentSchemaVersion, contribution.CurrentSchemaVersion);
        Assert.NotNull(contribution.Validate);
        Assert.Contains(registry.Panels, panel => panel.Id == "hyperlinks");
        Assert.Equal(
            ["New external link", "New page link", "New bookmark link", "New bookmark"],
            registry.PanelActions
                .OrderBy(action => action.Order)
                .Select(action => action.Label));
        var toolbar = Assert.Single(Assert.Single(registry.ToolbarGroups).Buttons);
        Assert.Equal("Hyperlinks", toolbar.Text);
        Assert.Equal(PluginToolbarButtonLayout.Large, toolbar.Layout);
        Assert.Equal(
            registry.Commands.Single(command => command.Title == "Hyperlinks").Id,
            toolbar.CommandId);
        Assert.Equal(
            ["New External Link", "New Page Link", "New Bookmark Link", "New Bookmark"],
            registry.Commands.Where(command => command.Title.StartsWith("New ", StringComparison.Ordinal))
                .OrderBy(command => command.Order)
                .Select(command => command.Title));
        Assert.Equal(4, registry.MenuItems.Count);
        Assert.All(registry.MenuItems, item => Assert.Contains(
            registry.Commands, command => command.Id == item.CommandId));
        var markdown = Assert.Single(registry.Markdown);
        var pdf = Assert.Single(registry.Pdf);
        var urlMark = new PluginInlineMarkValue(
            Guid.NewGuid(),
            HyperlinksPlugin.PluginId,
            HyperlinkPayload.TypeId,
            HyperlinkPayload.CurrentSchemaVersion,
            HyperlinkPayload.LinkToUrl("https://example.test"));
        Assert.Equal(
            "[label](<https://example.test>)",
            markdown.RenderMark!(urlMark, "label"));
        Assert.Equal(
            "label",
            markdown.RenderMark!(urlMark with
            {
                Payload = HyperlinkPayload.LinkToPage(Guid.NewGuid())
            }, "label"));
        Assert.Equal(
            "https://example.test",
            pdf.RenderMark!(urlMark, "label")!.LinkUri);
    }

    [Fact]
    public void IncludedToolbarGroupsDeclareTheirIntendedCommandFootprints()
    {
        var registry = new CapturingRegistry();
        new CodePlugin().RegisterContributions(registry);
        new DictionaryPlugin().RegisterContributions(registry);
        new HyperlinksPlugin().RegisterContributions(registry);
        new MathPlugin().RegisterContributions(registry);
        new CanvasPlugin().RegisterContributions(registry);

        Assert.Equal(
            ["Code block", "Dictionary", "Hyperlinks"],
            registry.ToolbarGroups
                .SelectMany(group => group.Buttons)
                .Where(button => button.Layout == PluginToolbarButtonLayout.Large)
                .Select(button => button.Text));
        Assert.All(
            registry.ToolbarGroups
                .Where(group => group.Title is "Math" or "Media")
                .SelectMany(group => group.Buttons),
            button => Assert.Equal(PluginToolbarButtonLayout.Compact, button.Layout));
    }

    [Fact]
    public void NativePanelsExposeDeclarativeHeaderActions()
    {
        var registry = new CapturingRegistry();
        new NavigationPlugin().RegisterContributions(registry);
        new LecternPlugin().RegisterContributions(registry);

        Assert.Equal(5, registry.PanelActions.Count);
        Assert.All(registry.PanelActions, action =>
        {
            Assert.Contains(registry.Panels, panel => panel.Id == action.PanelId);
            Assert.Contains(registry.Commands, command => command.Id == action.CommandId);
        });
        Assert.Contains(registry.PanelActions, action => action.Label == "Open PDF…");
        Assert.Contains(registry.PanelActions, action => action.Label == "New chapter");
    }

    [Fact]
    public void OnlyPluginsWithMeaningfulEditorAppearanceDeclareEditorThemes()
    {
        var registry = new CapturingRegistry();
        new NavigationPlugin().RegisterContributions(registry);
        new DictionaryPlugin().RegisterContributions(registry);
        new CodePlugin().RegisterContributions(registry);
        new MathPlugin().RegisterContributions(registry);
        new CanvasPlugin().RegisterContributions(registry);

        Assert.Contains(registry.Appearances, appearance =>
            appearance.SurfaceKind == PluginAppearanceSurfaceKind.Panel
            && appearance.TargetId == "navigator");
        Assert.Contains(registry.Appearances, appearance =>
            appearance.SurfaceKind == PluginAppearanceSurfaceKind.Editor
            && appearance.TargetId == "dictionary");
        Assert.Contains(registry.Appearances, appearance =>
            appearance.SurfaceKind == PluginAppearanceSurfaceKind.Editor
            && appearance.TargetId == "code");
        Assert.DoesNotContain(registry.Appearances, appearance => appearance.TargetId is "math" or "media");
    }

    [Fact]
    public void ImageValidatorRequiresOneMatchingAsset()
    {
        var registry = new CapturingRegistry();
        new CanvasPlugin().RegisterContributions(registry);
        var image = registry.Blocks.Single(item => item.TypeId == "image");
        var assetId = Guid.NewGuid();
        var payload = new JsonObject
        {
            ["assetId"] = assetId.ToString("D"),
            ["widthMm"] = 120,
            ["heightMm"] = 80,
            ["alignment"] = "center",
            ["alt"] = "Diagram",
            ["caption"] = null,
            ["preserveAspectRatio"] = true
        };

        Assert.True(image.Validate!(Value(payload, [assetId])).IsValid);
        Assert.False(image.Validate!(Value(payload.DeepClone().AsObject(), [Guid.NewGuid()])).IsValid);
    }

    private static PluginContentValue Canvas(params JsonObject[] strokes)
        => Value(new JsonObject
        {
            ["widthMm"] = 150,
            ["heightMm"] = 85,
            ["alignment"] = "center",
            ["backgroundHex"] = "#FFFFFFFF",
            ["caption"] = null,
            ["strokes"] = new JsonArray(strokes)
        });

    private static JsonObject ValidStroke(int pointCount)
        => new()
        {
            ["colorHex"] = "#FF111111",
            ["thicknessMm"] = 0.7,
            ["points"] = new JsonArray(Enumerable.Range(0, pointCount)
                .Select(_ => (JsonNode)new JsonObject { ["x"] = 0.5, ["y"] = 0.5 })
                .ToArray())
        };

    private static PluginContentValue Value(JsonObject data, ImmutableArray<Guid> assetIds = default)
        => new(
            Guid.NewGuid(),
            PluginPayload.FromJsonObject(data),
            assetIds.IsDefault ? [] : assetIds,
            new PluginRecoveryPresentation("fallback"));

    private sealed class CapturingRegistry : IPluginContributionRegistry
    {
        public List<PluginContentContribution> Blocks { get; } = [];
        public List<PluginContentContribution> Inline { get; } = [];
        public List<PluginInlineMarkContribution> InlineMarks { get; } = [];
        public List<PluginCommandContribution> Commands { get; } = [];
        public List<PluginMenuItemContribution> MenuItems { get; } = [];
        public List<PluginToolbarGroupContribution> ToolbarGroups { get; } = [];
        public List<PluginPanelContribution> Panels { get; } = [];
        public List<PluginPanelActionContribution> PanelActions { get; } = [];
        public List<PluginMarkdownProjectionContribution> Markdown { get; } = [];
        public List<PluginPdfProjectionContribution> Pdf { get; } = [];
        public List<PluginAppearanceContribution> Appearances { get; } = [];
        public void AddBlock(PluginContentContribution contribution) => Blocks.Add(contribution);
        public void AddInline(PluginContentContribution contribution) => Inline.Add(contribution);
        public void AddInlineMark(PluginInlineMarkContribution contribution) => InlineMarks.Add(contribution);
        public void AddCommand(PluginCommandContribution contribution) => Commands.Add(contribution);
        public void AddMenuItem(PluginMenuItemContribution contribution) => MenuItems.Add(contribution);
        public void AddToolbarGroup(PluginToolbarGroupContribution contribution) => ToolbarGroups.Add(contribution);
        public void AddPanel(PluginPanelContribution contribution) => Panels.Add(contribution);
        public void AddPanelAction(PluginPanelActionContribution contribution) => PanelActions.Add(contribution);
        public void AddImporter(PluginImporterContribution contribution) { }
        public void AddExporter(PluginExporterContribution contribution) { }
        public void AddMarkdownProjection(PluginMarkdownProjectionContribution contribution) => Markdown.Add(contribution);
        public void AddPdfProjection(PluginPdfProjectionContribution contribution) => Pdf.Add(contribution);
        public void AddDocumentState(PluginStateContribution contribution) { }
        public void AddEditorExtension(PluginEditorExtensionContribution contribution) { }
        public void AddFileDropHandler(PluginFileDropContribution contribution) { }
        public void AddAppearance(PluginAppearanceContribution contribution) => Appearances.Add(contribution);
    }
}
