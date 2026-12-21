using System.Collections.Immutable;
using System.Text.Json.Nodes;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using tndrft.ImportExport.Contracts;
using tndrft.Plugin.SDK;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact]
    public async Task SdkAdapterMapsAllHostNeutralContributionContracts()
    {
        var capabilities = new TrackingPluginCapabilities();
        var context = new PluginContext(
            "test.sdk", capabilities, capabilities, capabilities, capabilities,
            capabilities, capabilities, capabilities, CancellationToken.None);
        var registry = new PluginRegistry();
        Register(registry, "test.sdk",
            new SdkContributionProviderAdapter("test.sdk", context, new CompleteSdkProvider()));

        Xunit.Assert.Equal(5, registry.MenuItems.Count);
        var command = Xunit.Assert.Single(registry.Commands).Contribution;
        Xunit.Assert.True(command.CanExecute!());
        await command.ExecuteAsync(CancellationToken.None);

        var blockContract = Xunit.Assert.Single(registry.DocumentBlocks).Contribution;
        var block = PluginBlock.Create("test.sdk", "block", 2,
            PluginPayload.FromJsonObject(new JsonObject { ["value"] = 1 }),
            recoveryRepresentation: PluginRecoveryRepresentation.Create("Block", "fallback"));
        var editorNode = blockContract.ToEditorNode!(block);
        var restoredBlock = blockContract.FromEditorNode!(editorNode);
        Xunit.Assert.Equal("test.sdk", restoredBlock.PluginId);
        Xunit.Assert.Equal(2, blockContract.Migrate!(1, new JsonObject { ["value"] = 1 })["value"]!.GetValue<int>());
        Xunit.Assert.True(blockContract.ValidateContent!(block).IsValid);

        var inlineContract = Xunit.Assert.Single(registry.InlineContents).Contribution;
        var inline = PluginInlineContent.Create("test.sdk", "inline", 1, PluginPayload.EmptyObject);
        Xunit.Assert.Equal("inline", inlineContract.FromEditorNode!(inlineContract.ToEditorNode!(inline)).TypeId);
        Xunit.Assert.True(inlineContract.ValidateContent!(inline).IsValid);

        var state = Xunit.Assert.Single(registry.DocumentStates).Contribution;
        Xunit.Assert.Equal(2, state.Migrations![0].Apply(new JsonObject { ["value"] = 1 })["value"]!.GetValue<int>());
        Xunit.Assert.True(state.ValidateState!(PluginDocumentState.Create(
            "test.sdk", "state", 2, PluginPayload.EmptyObject)).IsValid);
        var toolbar = Xunit.Assert.Single(registry.ToolbarGroups).Contribution;
        Xunit.Assert.Equal("SDK", toolbar.Title);
        Xunit.Assert.Equal(
            HostToolbarButtonLayout.Wide,
            Xunit.Assert.Single(toolbar.Buttons).Layout);
        Xunit.Assert.Single(registry.Panels);
        var appearance = Xunit.Assert.Single(registry.Appearances).Contribution;
        Xunit.Assert.Equal(PluginAppearanceSurfaceKind.Panel, appearance.SurfaceKind);
        Xunit.Assert.Equal("test.sdk.panel", appearance.TargetId);
        Xunit.Assert.Equal(PluginThemeSlots.Background, Xunit.Assert.Single(appearance.Colors).Id);
        Xunit.Assert.Single(registry.Importers);
        Xunit.Assert.Single(registry.Exporters);
        Xunit.Assert.Empty(registry.EditorExtensions);
        await Xunit.Assert.Single(registry.FileDropHandlers).Contribution.HandleAsync(
            "sample.sdk", CancellationToken.None);
    }

    [Fact]
    public void SdkAdapterRejectsUnknownMenuSlotsThroughThePluginBoundary()
    {
        var capabilities = new TrackingPluginCapabilities();
        var context = new PluginContext(
            "test.invalid", capabilities, capabilities, capabilities, capabilities,
            capabilities, capabilities, capabilities, CancellationToken.None);
        var registry = new PluginRegistry();
        Xunit.Assert.Throws<InvalidOperationException>(() => Register(registry, "test.invalid",
            new SdkContributionProviderAdapter(
                "test.invalid", context, new InvalidMenuProvider())));
        Xunit.Assert.Equal(PluginState.Failed, Xunit.Assert.Single(registry.Plugins).State);
    }

    private sealed class CompleteSdkProvider : IPluginContributionProvider
    {
        public void RegisterContributions(IPluginContributionRegistry registry)
        {
            registry.AddCommand(new PluginCommandContribution(
                "test.sdk.command", "Command", (_, _) => ValueTask.CompletedTask, _ => true));
            foreach (var slot in Enum.GetValues<PluginMenuSlot>())
                registry.AddMenuItem(new PluginMenuItemContribution(
                    $"test.sdk.menu.{slot.ToString().ToLowerInvariant()}", slot, slot.ToString(), "test.sdk.command"));
            registry.AddToolbarGroup(new PluginToolbarGroupContribution(
                "test.sdk.toolbar", "SDK",
                [new PluginToolbarButtonContribution(
                    "test.sdk.toolbar.run", "test.sdk.command", "Toolbar", Text: "SDK")
                {
                    Layout = PluginToolbarButtonLayout.Wide
                }]));
            registry.AddPanel(new PluginPanelContribution(
                "test.sdk.panel", "Panel", PluginPanelPlacement.Right, 300));
            registry.AddAppearance(new PluginAppearanceContribution(
                "test.sdk.appearance",
                "Panel colors",
                PluginAppearanceSurfaceKind.Panel,
                "test.sdk.panel",
                [new PluginThemeColorSlot(
                    PluginThemeSlots.Background,
                    "Background",
                    "Content",
                    PluginThemeRole.Background)]));
            registry.AddImporter(new PluginImporterContribution("test.sdk.import", "Import", () => new TestImporter()));
            registry.AddExporter(new PluginExporterContribution("test.sdk.export", "Export", ".sdk", () => new TestExporter()));
            var migration = ImmutableArray.Create(new PluginMigrationStep(1, payload =>
                PluginPayload.FromJsonObject(new JsonObject { ["value"] = payload["value"]!.GetValue<int>() + 1 })));
            registry.AddBlock(new PluginContentContribution(
                "test.sdk.block", "block", 2, "testSdkBlock",
                value => value.Data,
                payload => new PluginContentValue(Guid.Empty, payload, [], new PluginRecoveryPresentation()),
                MinimumReadableSchemaVersion: 1,
                Migrations: migration,
                Validate: _ => PluginValidationResult.Valid));
            registry.AddInline(new PluginContentContribution(
                "test.sdk.inline", "inline", 1, "testSdkInline",
                value => value.Data,
                payload => new PluginContentValue(Guid.Empty, payload, [], new PluginRecoveryPresentation("Inline", "text")),
                Validate: _ => PluginValidationResult.Valid));
            registry.AddDocumentState(new PluginStateContribution(
                "test.sdk.state", "state", 2, Migrations: migration,
                Validate: _ => PluginValidationResult.Valid));
            registry.AddFileDropHandler(new PluginFileDropContribution(
                "test.sdk.drop", [".sdk"], (_, _, _) => ValueTask.CompletedTask));
        }
    }

    private sealed class InvalidMenuProvider : IPluginContributionProvider
    {
        public void RegisterContributions(IPluginContributionRegistry registry)
            => registry.AddMenuItem(new PluginMenuItemContribution(
                "test.invalid.menu", (PluginMenuSlot)999, "Invalid", "test.invalid.command"));
    }

    private sealed class TestImporter : IDocumentFormatImporter
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".sdk"];
        public ValueTask<ExchangeDocument> ImportAsync(Stream input, DocumentFormatImportContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(ExchangeDocument.Create("SDK", []));
    }

    private sealed class TestExporter : IDocumentFormatExporter
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".sdk"];
        public ValueTask ExportAsync(ExchangeDocument document, Stream output, DocumentFormatExportContext context, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
    }
}
