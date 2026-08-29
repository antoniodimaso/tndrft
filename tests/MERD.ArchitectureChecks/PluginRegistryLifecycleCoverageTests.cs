using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Extensibility;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class PluginRegistryLifecycleCoverageTests
{
    [Fact]
    public void StatusLifecycleLookupDiagnosticsAndSealAreObservable()
    {
        var registry = new MerdPluginRegistry();
        var active = Metadata("test.active");
        registry.Register(active, MerdPluginOrigin.Native, "active", ["commands"],
            Provider(r => r.AddCommand(new MerdCommandContribution(
                "test.command", "Command", _ => ValueTask.CompletedTask))));
        registry.RecordDisabled(Metadata("test.disabled"), MerdPluginOrigin.External,
            "disabled", [], "disabled by configuration");
        registry.RecordUnavailable(Metadata("test.incompatible"), MerdPluginState.Incompatible,
            MerdPluginOrigin.External, "incompatible", [], "host version mismatch");
        registry.RecordUnavailable(Metadata("test.failed"), MerdPluginState.Failed,
            MerdPluginOrigin.External, "failed", [], "load failed");

        Assert.True(registry.TryGetCommand("test.command", out var command));
        Assert.Equal(active.Id, command!.Owner.Id);
        Assert.False(registry.TryGetCommand("missing", out _));
        Assert.False(registry.TryGetDocumentBlock("test.active", "missing", out _));
        Assert.False(registry.TryGetInlineContent("test.active", "missing", out _));
        Assert.False(registry.TryGetDocumentState("test.active", "missing", out _));

        var snapshot = registry.CreateDiagnosticSnapshot();
        Assert.Contains("test.active", snapshot);
        Assert.Contains("disabled by configuration", snapshot);
        Assert.Contains("commands: test.command[test.active]", snapshot);

        registry.Fail("unknown", "ignored");
        registry.Fail("test.active", "runtime failure");
        Assert.Empty(registry.Commands);
        Assert.Equal(MerdPluginState.Failed,
            registry.Plugins.Single(plugin => plugin.Metadata.Id == "test.active").State);

        registry.Seal();
        var commands = registry.Commands;
        var plugins = registry.Plugins;
        Assert.Same(commands, registry.Commands);
        Assert.Same(plugins, registry.Plugins);
        Assert.Throws<InvalidOperationException>(() => registry.RecordDisabled(
            Metadata("test.late"), MerdPluginOrigin.External, "late", [], "late"));
    }

    [Fact]
    public void InvalidStatusTransitionsAndDuplicatePluginsAreRejected()
    {
        var registry = new MerdPluginRegistry();
        var metadata = Metadata("test.duplicate");
        registry.RecordDisabled(metadata, MerdPluginOrigin.External, "package", [], "disabled");

        Assert.Throws<InvalidOperationException>(() => registry.RecordDisabled(
            metadata, MerdPluginOrigin.External, "package", [], "disabled"));
        Assert.Throws<InvalidOperationException>(() => registry.RecordUnavailable(
            metadata, MerdPluginState.Failed, MerdPluginOrigin.External, "package", [], "failed"));
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.RecordUnavailable(
            Metadata("test.invalid-state"), MerdPluginState.Active,
            MerdPluginOrigin.External, "package", [], "invalid"));
    }

    [Fact]
    public void InvalidContributionShapesAreRolledBackIndependently()
    {
        var cases = new (string Id, string[] Capabilities, Action<IMerdPluginRegistry> Add)[]
        {
            ("command", ["commands"], r => r.AddCommand(
                new MerdCommandContribution("bad.command", string.Empty, _ => ValueTask.CompletedTask))),
            ("command-handler", ["commands"], r => r.AddCommand(
                new MerdCommandContribution("bad.command.handler", "Bad", null!))),
            ("menu-slot", ["menus"], r => r.AddMenuItem(
                new MerdMenuItemContribution("bad.menu", "unknown", "Bad", "missing.command"))),
            ("menu-label", ["menus"], r => r.AddMenuItem(
                new MerdMenuItemContribution("bad.menu.label", MerdMenuSlots.File, string.Empty, "missing.command"))),
            ("menu-command", ["menus"], r => r.AddMenuItem(
                new MerdMenuItemContribution("bad.menu.command", MerdMenuSlots.File, "Bad", "bad command"))),
            ("menu-reference", ["menus"], r => r.AddMenuItem(
                new MerdMenuItemContribution("bad.menu.reference", MerdMenuSlots.File, "Bad", "missing.command"))),
            ("toolbar", ["toolbar"], r => r.AddToolbarItem(
                new MerdToolbarItemContribution("bad.toolbar", MerdToolbarGroups.Insert,
                    "missing.command", "Bad"))),
            ("panel", ["panels"], r => r.AddPanel(
                new MerdPanelContribution("bad.panel", "Bad", MerdPanelPlacement.Left,
                    double.NaN))),
            ("panel-title", ["panels"], r => r.AddPanel(
                new MerdPanelContribution("bad.panel.title", string.Empty, MerdPanelPlacement.Left,
                    200))),
            ("panel-action-label", ["commands", "panels"], r =>
            {
                r.AddCommand(new MerdCommandContribution("bad.panel.action.command", "Command", _ => ValueTask.CompletedTask));
                r.AddPanel(new MerdPanelContribution("bad.panel.action.panel", "Panel", MerdPanelPlacement.Left, 200));
                r.AddPanelAction(new MerdPanelActionContribution(
                    "bad.panel.action", "bad.panel.action.panel", string.Empty, "bad.panel.action.command"));
            }),
            ("importer", ["importers"], r => r.AddImporter(
                new MerdImporterContribution("bad.importer", string.Empty, null!))),
            ("importer-factory", ["importers"], r => r.AddImporter(
                new MerdImporterContribution("bad.importer.factory", "Bad", null!))),
            ("exporter", ["exporters"], r => r.AddExporter(
                new MerdExporterContribution("bad.exporter", "Bad", string.Empty, null!))),
            ("exporter-title", ["exporters"], r => r.AddExporter(
                new MerdExporterContribution("bad.exporter.title", string.Empty, ".bad", null!))),
            ("exporter-factory", ["exporters"], r => r.AddExporter(
                new MerdExporterContribution("bad.exporter.factory", "Bad", ".bad", null!))),
            ("block-range", ["document-content"], r => r.AddDocumentBlock(
                new MerdDocumentBlockContribution("bad.block.range", "content", 1,
                    MinimumReadableSchemaVersion: 2))),
            ("block-mapper-pair", ["document-content"], r => r.AddDocumentBlock(
                new MerdDocumentBlockContribution("bad.block.mapper", "content", 1, "badBlock",
                    ToEditorNode: _ => new JsonObject()))),
            ("block-dual-mapper", ["document-content"], r => r.AddDocumentBlock(
                new MerdDocumentBlockContribution("bad.block.dual", "content", 1, "badBlock",
                    ToEditorNode: _ => new JsonObject(),
                    FromEditorNode: _ => PluginBlock.Create("test.plugin", "content", 1, PluginPayload.EmptyObject),
                    ToEditorNodeWithContext: (_, _) => new JsonObject()))),
            ("block-dual-from", ["document-content"], r => r.AddDocumentBlock(
                new MerdDocumentBlockContribution("bad.block.dual.from", "content", 1, "badBlock",
                    ToEditorNode: _ => new JsonObject(),
                    FromEditorNode: _ => PluginBlock.Create("test.plugin", "content", 1, PluginPayload.EmptyObject),
                    FromEditorNodeWithContext: (_, _) => PluginBlock.Create(
                        "test.plugin", "content", 1, PluginPayload.EmptyObject)))),
            ("inline-mapper-pair", ["document-content"], r => r.AddInlineContent(
                new MerdInlineContentContribution("bad.inline.mapper", "content", 1, "badInline",
                    ToEditorNode: _ => new JsonObject()))),
            ("inline-dual-mapper", ["document-content"], r => r.AddInlineContent(
                new MerdInlineContentContribution("bad.inline.dual", "content", 1, "badInline",
                    ToEditorNode: _ => new JsonObject(),
                    FromEditorNode: _ => PluginInlineContent.Create(
                        "test.plugin", "content", 1, PluginPayload.EmptyObject),
                    ToEditorNodeWithContext: (_, _) => new JsonObject()))),
            ("state-range", ["state"], r => r.AddDocumentState(
                new MerdDocumentStateContribution("bad.state.range", "state", 1,
                    MinimumReadableSchemaVersion: 2))),
            ("state-migrations", ["state"], r => r.AddDocumentState(
                new MerdDocumentStateContribution("bad.state.migrations", "state", 2,
                    Migrations: []))),
            ("editor-path", ["editor"], r => r.AddEditorExtension(
                new MerdEditorExtensionContribution("bad.editor.path", string.Empty))),
            ("editor-missing", ["editor"], r => r.AddEditorExtension(
                new MerdEditorExtensionContribution("bad.editor.missing", Path.GetFullPath("missing-editor.js")))),
            ("file-drop-empty", ["file-drop"], r => r.AddFileDropHandler(
                new MerdFileDropContribution("bad.drop.empty", [], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-extension", ["file-drop"], r => r.AddFileDropHandler(
                new MerdFileDropContribution("bad.drop.extension", ["exe"], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-whitespace", ["file-drop"], r => r.AddFileDropHandler(
                new MerdFileDropContribution("bad.drop.whitespace", [" "], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-short", ["file-drop"], r => r.AddFileDropHandler(
                new MerdFileDropContribution("bad.drop.short", ["."], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-character", ["file-drop"], r => r.AddFileDropHandler(
                new MerdFileDropContribution("bad.drop.character", [".bad!"], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-handler", ["file-drop"], r => r.AddFileDropHandler(
                new MerdFileDropContribution("bad.drop.handler", [".bad"], null!))),
            ("menu-capability", ["commands"], r =>
            {
                r.AddCommand(new MerdCommandContribution("cap.menu.command", "Command", _ => ValueTask.CompletedTask));
                r.AddMenuItem(new MerdMenuItemContribution(
                    "cap.menu", MerdMenuSlots.File, "Menu", "cap.menu.command"));
            }),
            ("toolbar-capability", ["commands"], r =>
            {
                r.AddCommand(new MerdCommandContribution("cap.toolbar.command", "Command", _ => ValueTask.CompletedTask));
                r.AddToolbarItem(new MerdToolbarItemContribution(
                    "cap.toolbar", MerdToolbarGroups.Insert, "cap.toolbar.command", "Toolbar", Text: "T"));
            }),
            ("panel-capability", [], r => r.AddPanel(
                new MerdPanelContribution(
                    "cap.panel", "Panel", MerdPanelPlacement.Left, 240))),
            ("importer-capability", [], r => r.AddImporter(
                new MerdImporterContribution("cap.importer", "Importer", () => new Importer()))),
            ("exporter-capability", [], r => r.AddExporter(
                new MerdExporterContribution("cap.exporter", "Exporter", ".cap", () => new Exporter()))),
            ("drop-capability", [], r => r.AddFileDropHandler(
                new MerdFileDropContribution("cap.drop", [".cap"], (_, _) => ValueTask.CompletedTask))),
            ("state-capability", [], r => r.AddDocumentState(
                new MerdDocumentStateContribution("cap.state", "state", 1))),
            ("block-capability", [], r => r.AddDocumentBlock(
                new MerdDocumentBlockContribution("cap.block", "block", 1))),
            ("inline-capability", [], r => r.AddInlineContent(
                new MerdInlineContentContribution("cap.inline", "inline", 1))),
            ("editor-capability", [], r => r.AddEditorExtension(
                new MerdEditorExtensionContribution(
                    "cap.editor", typeof(PluginRegistryLifecycleCoverageTests).Assembly.Location)))
        };

        foreach (var item in cases)
        {
            var registry = new MerdPluginRegistry();
            Assert.Throws<InvalidOperationException>(() => registry.Register(
                Metadata($"test.invalid.{item.Id}"), MerdPluginOrigin.External, item.Id,
                item.Capabilities, Provider(item.Add)));
            Assert.Empty(registry.Commands);
            Assert.Empty(registry.MenuItems);
            Assert.Empty(registry.ToolbarItems);
            Assert.Empty(registry.Panels);
            Assert.Empty(registry.PanelActions);
            Assert.Empty(registry.Importers);
            Assert.Empty(registry.Exporters);
            Assert.Empty(registry.FileDropHandlers);
            Assert.Equal(MerdPluginState.Failed, registry.Plugins.Single().State);
        }
    }

    private static MerdPluginMetadata Metadata(string id)
        => new(id, id, "architecture-checks", new Version(1, 0));

    private static DelegateProvider Provider(Action<IMerdPluginRegistry> register)
        => new DelegateProvider(register);

    private sealed class DelegateProvider(Action<IMerdPluginRegistry> register) : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry) => register(registry);
    }

    private sealed class Lifetime : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class Importer : IDocumentImporter
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".cap"];
        public Task<MerdProject> ImportAsync(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(MerdProject.CreateNew());
    }

    private sealed class Exporter : IDocumentExporter
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".cap"];
        public Task ExportAsync(MerdProject project, string path, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
