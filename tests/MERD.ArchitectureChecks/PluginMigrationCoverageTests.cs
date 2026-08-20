using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class MerdArchitectureTests
{
    [Fact]
    public void PluginMigrationTraversesStatesBlocksParagraphsAndLists()
    {
        var registry = new MerdPluginRegistry();
        Register(registry, "test.migrate", new SuccessfulMigrationProvider());
        var inline = PluginInlineContent.Create(
            "test.migrate", "inline", 1,
            PluginPayload.FromJsonObject(new JsonObject { ["version"] = 1 }));
        var blocks = new DocumentBlock[]
        {
            PluginBlock.Create("test.migrate", "block", 1,
                PluginPayload.FromJsonObject(new JsonObject { ["version"] = 1 })),
            ParagraphBlock.Create(ParagraphRole.Normal, ParagraphStyle.Default,
                [InlineRun.FromText("plain"), InlineRun.FromText("").WithPluginContent(inline)]),
            ListBlock.Create(false, 1,
                [ListItemContent.Create(ParagraphStyle.Default, [InlineRun.FromText("").WithPluginContent(inline)])]),
            HorizontalRuleBlock.Create()
        };
        var page = PageContent.Create(blocks);
        var created = MerdProject.CreateNew("migration");
        var document = created.Document
            .WithNodes([DocumentNode.Chapter("Chapter").WithChildren([DocumentNode.PageNode("Page").WithPage(page)])])
            .WithPluginStates([PluginDocumentState.Create(
                "test.migrate", "state", 1,
                PluginPayload.FromJsonObject(new JsonObject { ["version"] = 1 }))]);

        var migrated = PluginContentMigration.Apply(created.WithDocument(document), registry);

        Xunit.Assert.Equal(3, Xunit.Assert.Single(migrated.Document.PluginStates).SchemaVersion);
        var migratedBlocks = migrated.Document.FindFirstPage()!.Page!.Blocks;
        Xunit.Assert.Equal(2, Xunit.Assert.IsType<PluginBlock>(migratedBlocks[0]).SchemaVersion);
        Xunit.Assert.Equal(2, Xunit.Assert.IsType<ParagraphBlock>(migratedBlocks[1]).Runs[1].PluginContent!.SchemaVersion);
        Xunit.Assert.Equal(2, Xunit.Assert.IsType<ListBlock>(migratedBlocks[2]).Items[0].Runs[0].PluginContent!.SchemaVersion);
        Xunit.Assert.Empty(migrated.Document.PluginQuarantine);
    }

    private sealed class SuccessfulMigrationProvider : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
        {
            static JsonObject Upgrade(int _, JsonObject payload)
            {
                payload["version"] = 2;
                return payload;
            }
            registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "test.migrate.block", "block", 2, MinimumReadableSchemaVersion: 1, Migrate: Upgrade));
            registry.AddInlineContent(new MerdInlineContentContribution(
                "test.migrate.inline", "inline", 2, MinimumReadableSchemaVersion: 1, Migrate: Upgrade));
            registry.AddDocumentState(new MerdDocumentStateContribution(
                "test.migrate.state", "state", 3, 1,
                [
                    new MerdJsonMigrationStep(1, payload => { payload["version"] = 2; return payload; }),
                    new MerdJsonMigrationStep(2, payload => { payload["version"] = 3; return payload; })
                ]));
        }
    }
}
