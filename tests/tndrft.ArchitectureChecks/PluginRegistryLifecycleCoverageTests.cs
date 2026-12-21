using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Extensibility;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class PluginRegistryLifecycleCoverageTests
{
    [Fact]
    public void StatusLifecycleLookupDiagnosticsAndSealAreObservable()
    {
        var registry = new PluginRegistry();
        var active = Metadata("test.active");
        registry.Register(active, PluginOrigin.Native, "active", ["commands"],
            Provider(r => r.AddCommand(new HostCommandContribution(
                "test.command", "Command", _ => ValueTask.CompletedTask))));
        registry.RecordDisabled(Metadata("test.disabled"), PluginOrigin.External,
            "disabled", [], "disabled by configuration");
        registry.RecordUnavailable(Metadata("test.incompatible"), PluginState.Incompatible,
            PluginOrigin.External, "incompatible", [], "host version mismatch");
        registry.RecordUnavailable(Metadata("test.failed"), PluginState.Failed,
            PluginOrigin.External, "failed", [], "load failed");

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
        Assert.Equal(PluginState.Failed,
            registry.Plugins.Single(plugin => plugin.Metadata.Id == "test.active").State);

        registry.Seal();
        var commands = registry.Commands;
        var plugins = registry.Plugins;
        Assert.Same(commands, registry.Commands);
        Assert.Same(plugins, registry.Plugins);
        Assert.Throws<InvalidOperationException>(() => registry.RecordDisabled(
            Metadata("test.late"), PluginOrigin.External, "late", [], "late"));
    }

    [Fact]
    public void InvalidStatusTransitionsAndDuplicatePluginsAreRejected()
    {
        var registry = new PluginRegistry();
        var metadata = Metadata("test.duplicate");
        registry.RecordDisabled(metadata, PluginOrigin.External, "package", [], "disabled");

        Assert.Throws<InvalidOperationException>(() => registry.RecordDisabled(
            metadata, PluginOrigin.External, "package", [], "disabled"));
        Assert.Throws<InvalidOperationException>(() => registry.RecordUnavailable(
            metadata, PluginState.Failed, PluginOrigin.External, "package", [], "failed"));
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.RecordUnavailable(
            Metadata("test.invalid-state"), PluginState.Active,
            PluginOrigin.External, "package", [], "invalid"));
    }

    [Fact]
    public void InvalidContributionShapesAreRolledBackIndependently()
    {
        var cases = new (string Id, string[] Capabilities, Action<IPluginRegistry> Add)[]
        {
            ("command", ["commands"], r => r.AddCommand(
                new HostCommandContribution("bad.command", string.Empty, _ => ValueTask.CompletedTask))),
            ("command-handler", ["commands"], r => r.AddCommand(
                new HostCommandContribution("bad.command.handler", "Bad", null!))),
            ("menu-slot", ["menus"], r => r.AddMenuItem(
                new HostMenuItemContribution("bad.menu", "unknown", "Bad", "missing.command"))),
            ("menu-label", ["menus"], r => r.AddMenuItem(
                new HostMenuItemContribution("bad.menu.label", HostMenuSlots.File, string.Empty, "missing.command"))),
            ("menu-command", ["menus"], r => r.AddMenuItem(
                new HostMenuItemContribution("bad.menu.command", HostMenuSlots.File, "Bad", "bad command"))),
            ("menu-reference", ["menus"], r => r.AddMenuItem(
                new HostMenuItemContribution("bad.menu.reference", HostMenuSlots.File, "Bad", "missing.command"))),
            ("toolbar", ["toolbar"], r => r.AddToolbarGroup(
                new HostToolbarGroupContribution("bad.toolbar", "Bad",
                    [new HostToolbarButtonContribution(
                        "bad.toolbar.button", "missing.command", "Bad", Text: "B")]))),
            ("toolbar-layout", ["commands", "toolbar"], r =>
            {
                r.AddCommand(new HostCommandContribution(
                    "bad.toolbar.layout.command", "Command", _ => ValueTask.CompletedTask));
                r.AddToolbarGroup(new HostToolbarGroupContribution(
                    "bad.toolbar.layout", "Bad",
                    [new HostToolbarButtonContribution(
                        "bad.toolbar.layout.button", "bad.toolbar.layout.command", "Bad", Text: "B")
                    {
                        Layout = (HostToolbarButtonLayout)999
                    }]));
            }),
            ("toolbar-large-text", ["commands", "toolbar"], r =>
            {
                r.AddCommand(new HostCommandContribution(
                    "bad.toolbar.large.command", "Command", _ => ValueTask.CompletedTask));
                r.AddToolbarGroup(new HostToolbarGroupContribution(
                    "bad.toolbar.large", "Bad",
                    [new HostToolbarButtonContribution(
                        "bad.toolbar.large.button", "bad.toolbar.large.command", "Bad", Icon: "icon.png")
                    {
                        Layout = HostToolbarButtonLayout.Large
                    }]));
            }),
            ("toolbar-wide-text", ["commands", "toolbar"], r =>
            {
                r.AddCommand(new HostCommandContribution(
                    "bad.toolbar.wide.command", "Command", _ => ValueTask.CompletedTask));
                r.AddToolbarGroup(new HostToolbarGroupContribution(
                    "bad.toolbar.wide", "Bad",
                    [new HostToolbarButtonContribution(
                        "bad.toolbar.wide.button", "bad.toolbar.wide.command", "Bad", Icon: "icon.png")
                    {
                        Layout = HostToolbarButtonLayout.Wide
                    }]));
            }),
            ("panel", ["panels"], r => r.AddPanel(
                new HostPanelContribution("bad.panel", "Bad", HostPanelPlacement.Left,
                    double.NaN))),
            ("panel-title", ["panels"], r => r.AddPanel(
                new HostPanelContribution("bad.panel.title", string.Empty, HostPanelPlacement.Left,
                    200))),
            ("panel-action-label", ["commands", "panels"], r =>
            {
                r.AddCommand(new HostCommandContribution("bad.panel.action.command", "Command", _ => ValueTask.CompletedTask));
                r.AddPanel(new HostPanelContribution("bad.panel.action.panel", "Panel", HostPanelPlacement.Left, 200));
                r.AddPanelAction(new HostPanelActionContribution(
                    "bad.panel.action", "bad.panel.action.panel", string.Empty, "bad.panel.action.command"));
            }),
            ("importer", ["importers"], r => r.AddImporter(
                new HostImporterContribution("bad.importer", string.Empty, null!))),
            ("importer-factory", ["importers"], r => r.AddImporter(
                new HostImporterContribution("bad.importer.factory", "Bad", null!))),
            ("exporter", ["exporters"], r => r.AddExporter(
                new HostExporterContribution("bad.exporter", "Bad", string.Empty, null!))),
            ("exporter-title", ["exporters"], r => r.AddExporter(
                new HostExporterContribution("bad.exporter.title", string.Empty, ".bad", null!))),
            ("exporter-factory", ["exporters"], r => r.AddExporter(
                new HostExporterContribution("bad.exporter.factory", "Bad", ".bad", null!))),
            ("block-range", ["document-content"], r => r.AddDocumentBlock(
                new ProjectDocumentBlockContribution("bad.block.range", "content", 1,
                    MinimumReadableSchemaVersion: 2))),
            ("block-mapper-pair", ["document-content"], r => r.AddDocumentBlock(
                new ProjectDocumentBlockContribution("bad.block.mapper", "content", 1, "badBlock",
                    ToEditorNode: _ => new JsonObject()))),
            ("block-dual-mapper", ["document-content"], r => r.AddDocumentBlock(
                new ProjectDocumentBlockContribution("bad.block.dual", "content", 1, "badBlock",
                    ToEditorNode: _ => new JsonObject(),
                    FromEditorNode: _ => PluginBlock.Create("test.plugin", "content", 1, PluginPayload.EmptyObject),
                    ToEditorNodeWithContext: (_, _) => new JsonObject()))),
            ("block-dual-from", ["document-content"], r => r.AddDocumentBlock(
                new ProjectDocumentBlockContribution("bad.block.dual.from", "content", 1, "badBlock",
                    ToEditorNode: _ => new JsonObject(),
                    FromEditorNode: _ => PluginBlock.Create("test.plugin", "content", 1, PluginPayload.EmptyObject),
                    FromEditorNodeWithContext: (_, _) => PluginBlock.Create(
                        "test.plugin", "content", 1, PluginPayload.EmptyObject)))),
            ("inline-mapper-pair", ["document-content"], r => r.AddInlineContent(
                new HostInlineContentContribution("bad.inline.mapper", "content", 1, "badInline",
                    ToEditorNode: _ => new JsonObject()))),
            ("inline-dual-mapper", ["document-content"], r => r.AddInlineContent(
                new HostInlineContentContribution("bad.inline.dual", "content", 1, "badInline",
                    ToEditorNode: _ => new JsonObject(),
                    FromEditorNode: _ => PluginInlineContent.Create(
                        "test.plugin", "content", 1, PluginPayload.EmptyObject),
                    ToEditorNodeWithContext: (_, _) => new JsonObject()))),
            ("state-range", ["state"], r => r.AddDocumentState(
                new ProjectDocumentStateContribution("bad.state.range", "state", 1,
                    MinimumReadableSchemaVersion: 2))),
            ("state-migrations", ["state"], r => r.AddDocumentState(
                new ProjectDocumentStateContribution("bad.state.migrations", "state", 2,
                    Migrations: []))),
            ("editor-path", ["editor"], r => r.AddEditorExtension(
                new HostEditorExtensionContribution("bad.editor.path", string.Empty))),
            ("editor-missing", ["editor"], r => r.AddEditorExtension(
                new HostEditorExtensionContribution("bad.editor.missing", Path.GetFullPath("missing-editor.js")))),
            ("file-drop-empty", ["file-drop"], r => r.AddFileDropHandler(
                new HostFileDropContribution("bad.drop.empty", [], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-extension", ["file-drop"], r => r.AddFileDropHandler(
                new HostFileDropContribution("bad.drop.extension", ["exe"], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-whitespace", ["file-drop"], r => r.AddFileDropHandler(
                new HostFileDropContribution("bad.drop.whitespace", [" "], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-short", ["file-drop"], r => r.AddFileDropHandler(
                new HostFileDropContribution("bad.drop.short", ["."], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-character", ["file-drop"], r => r.AddFileDropHandler(
                new HostFileDropContribution("bad.drop.character", [".bad!"], (_, _) => ValueTask.CompletedTask))),
            ("file-drop-handler", ["file-drop"], r => r.AddFileDropHandler(
                new HostFileDropContribution("bad.drop.handler", [".bad"], null!))),
            ("menu-capability", ["commands"], r =>
            {
                r.AddCommand(new HostCommandContribution("cap.menu.command", "Command", _ => ValueTask.CompletedTask));
                r.AddMenuItem(new HostMenuItemContribution(
                    "cap.menu", HostMenuSlots.File, "Menu", "cap.menu.command"));
            }),
            ("toolbar-capability", ["commands"], r =>
            {
                r.AddCommand(new HostCommandContribution("cap.toolbar.command", "Command", _ => ValueTask.CompletedTask));
                r.AddToolbarGroup(new HostToolbarGroupContribution(
                    "cap.toolbar", "Toolbar",
                    [new HostToolbarButtonContribution(
                        "cap.toolbar.button", "cap.toolbar.command", "Toolbar", Text: "T")]));
            }),
            ("panel-capability", [], r => r.AddPanel(
                new HostPanelContribution(
                    "cap.panel", "Panel", HostPanelPlacement.Left, 240))),
            ("importer-capability", [], r => r.AddImporter(
                new HostImporterContribution("cap.importer", "Importer", () => new Importer()))),
            ("exporter-capability", [], r => r.AddExporter(
                new HostExporterContribution("cap.exporter", "Exporter", ".cap", () => new Exporter()))),
            ("drop-capability", [], r => r.AddFileDropHandler(
                new HostFileDropContribution("cap.drop", [".cap"], (_, _) => ValueTask.CompletedTask))),
            ("state-capability", [], r => r.AddDocumentState(
                new ProjectDocumentStateContribution("cap.state", "state", 1))),
            ("block-capability", [], r => r.AddDocumentBlock(
                new ProjectDocumentBlockContribution("cap.block", "block", 1))),
            ("inline-capability", [], r => r.AddInlineContent(
                new HostInlineContentContribution("cap.inline", "inline", 1))),
            ("editor-capability", [], r => r.AddEditorExtension(
                new HostEditorExtensionContribution(
                    "cap.editor", typeof(PluginRegistryLifecycleCoverageTests).Assembly.Location)))
        };

        foreach (var item in cases)
        {
            var registry = new PluginRegistry();
            Assert.Throws<InvalidOperationException>(() => registry.Register(
                Metadata($"test.invalid.{item.Id}"), PluginOrigin.External, item.Id,
                item.Capabilities, Provider(item.Add)));
            Assert.Empty(registry.Commands);
            Assert.Empty(registry.MenuItems);
            Assert.Empty(registry.ToolbarGroups);
            Assert.Empty(registry.Panels);
            Assert.Empty(registry.PanelActions);
            Assert.Empty(registry.Importers);
            Assert.Empty(registry.Exporters);
            Assert.Empty(registry.FileDropHandlers);
            Assert.Equal(PluginState.Failed, registry.Plugins.Single().State);
        }
    }

    [Fact]
    public void ToolbarGroupLimitsAndOwnershipAreAtomic()
    {
        AssertToolbarRegistrationFails("test.toolbar.too-many", registry =>
        {
            registry.AddCommand(new HostCommandContribution(
                "test.toolbar.too-many.command", "Command", _ => ValueTask.CompletedTask));
            registry.AddToolbarGroup(new HostToolbarGroupContribution(
                "test.toolbar.too-many.group", "Too many",
                Enumerable.Range(0, 17)
                    .Select(index => new HostToolbarButtonContribution(
                        $"test.toolbar.too-many.button-{index}",
                        "test.toolbar.too-many.command",
                        "Button",
                        Text: "B"))
                    .ToArray()));
        });

        AssertToolbarRegistrationFails("test.toolbar.multiple", registry =>
        {
            registry.AddCommand(new HostCommandContribution(
                "test.toolbar.multiple.command", "Command", _ => ValueTask.CompletedTask));
            registry.AddToolbarGroup(Group("test.toolbar.multiple.first", "test.toolbar.multiple.command"));
            registry.AddToolbarGroup(Group("test.toolbar.multiple.second", "test.toolbar.multiple.command"));
        });

        AssertToolbarRegistrationFails("test.toolbar.owner", registry =>
        {
            registry.AddCommand(new HostCommandContribution(
                "test.toolbar.owner.command", "Command", _ => ValueTask.CompletedTask));
            registry.AddToolbarGroup(Group("another.plugin.group", "test.toolbar.owner.command"));
        });

        AssertToolbarRegistrationFails("test.toolbar.asset", registry =>
        {
            registry.AddCommand(new HostCommandContribution(
                "test.toolbar.asset.command", "Command", _ => ValueTask.CompletedTask));
            registry.AddToolbarGroup(new HostToolbarGroupContribution(
                "test.toolbar.asset.group",
                "Missing asset",
                [new HostToolbarButtonContribution(
                    "test.toolbar.asset.button",
                    "test.toolbar.asset.command",
                    "Button",
                    Icon: "Assets/missing.png")]));
        });

        var foreignCommand = new PluginRegistry();
        foreignCommand.RegisterCore(registry => registry.AddCommand(
            new HostCommandContribution("core.command", "Core", _ => ValueTask.CompletedTask)));
        Assert.Throws<InvalidOperationException>(() => foreignCommand.Register(
            Metadata("test.toolbar.foreign"),
            PluginOrigin.External,
            "test.toolbar.foreign",
            ["toolbar"],
            Provider(registry => registry.AddToolbarGroup(
                Group("test.toolbar.foreign.group", "core.command")))));
        Assert.Single(foreignCommand.Commands);
        Assert.Empty(foreignCommand.ToolbarGroups);

        static HostToolbarGroupContribution Group(string id, string commandId)
            => new(id, "Group", [new HostToolbarButtonContribution(id + ".button", commandId, "Button", Text: "B")]);

        static void AssertToolbarRegistrationFails(string pluginId, Action<IPluginRegistry> register)
        {
            var registry = new PluginRegistry();
            Assert.Throws<InvalidOperationException>(() => registry.Register(
                Metadata(pluginId), PluginOrigin.External, pluginId,
                ["commands", "toolbar"], Provider(register)));
            Assert.Empty(registry.Commands);
            Assert.Empty(registry.ToolbarGroups);
            Assert.Equal(PluginState.Failed, Assert.Single(registry.Plugins).State);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LargeToolbarIconsRejectInvalidOrInsufficientPngsAtomically(bool validHeader)
    {
        var package = Directory.CreateTempSubdirectory("toolbar-icon-");
        try
        {
            var iconPath = Path.Combine(package.FullName, "large.png");
            File.WriteAllBytes(iconPath, validHeader ? InsufficientPngHeader() : [0x00]);
            var registry = new PluginRegistry();

            Assert.Throws<InvalidOperationException>(() => registry.Register(
                Metadata("test.toolbar.large-icon"),
                PluginOrigin.External,
                package.FullName,
                ["commands", "toolbar"],
                Provider(contributions =>
                {
                    contributions.AddCommand(new HostCommandContribution(
                        "test.toolbar.large-icon.command", "Command", _ => ValueTask.CompletedTask));
                    contributions.AddToolbarGroup(new HostToolbarGroupContribution(
                        "test.toolbar.large-icon.group", "Large",
                        [new HostToolbarButtonContribution(
                            "test.toolbar.large-icon.button",
                            "test.toolbar.large-icon.command",
                            "Large",
                            Icon: "large.png",
                            Text: "Large")
                        {
                            Layout = HostToolbarButtonLayout.Large
                        }]));
                })));

            Assert.Empty(registry.Commands);
            Assert.Empty(registry.ToolbarGroups);
            Assert.Equal(PluginState.Failed, Assert.Single(registry.Plugins).State);
        }
        finally
        {
            Directory.Delete(package.FullName, recursive: true);
        }

        static byte[] InsufficientPngHeader()
        {
            byte[] header =
            [
                0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
                0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
                0x00, 0x00, 0x00, 0x10, 0x00, 0x00, 0x00, 0x10,
                0x08, 0x06, 0x00, 0x00, 0x00,
                0x00, 0x00, 0x00, 0x00
            ];
            return header;
        }
    }

    private static PluginMetadata Metadata(string id)
        => new(id, id, "architecture-checks", new Version(1, 0));

    private static DelegateProvider Provider(Action<IPluginRegistry> register)
        => new DelegateProvider(register);

    private sealed class DelegateProvider(Action<IPluginRegistry> register) : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry) => register(registry);
    }

    private sealed class Lifetime : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class Importer : IDocumentImporter
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".cap"];
        public Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(DocumentProject.CreateNew());
    }

    private sealed class Exporter : IDocumentExporter
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".cap"];
        public Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
