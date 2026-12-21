using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using tndrft.Extensibility.Services;
using tndrft.Infrastructure.Storage;
using tndrft.Plugin.SDK;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class QuarantineBehaviorTests
{
    private const string PluginId = "test.invalid";

    [Fact]
    public void QuarantineAccumulatorRetainsFirstEntryAndOrdinalOrder()
    {
        var contentId = Guid.NewGuid();
        var first = QuarantineEntry(contentId, "test.plugin", "content");
        var accumulator = new PluginQuarantineAccumulator([first]);
        var duplicate = QuarantineEntry(contentId, "test.plugin", "content");
        var caseVariant = QuarantineEntry(contentId, "TEST.PLUGIN", "content");

        accumulator.Add(duplicate);
        accumulator.Add(caseVariant);

        var entries = accumulator.ToImmutable();
        Assert.Equal(2, entries.Length);
        Assert.Same(first, entries[0]);
        Assert.Same(caseVariant, entries[1]);
    }

    [Fact]
    public async Task InvalidRegisteredContentBecomesInactiveWhileUnavailableContentIsPreserved()
    {
        var registry = new PluginRegistry();
        registry.Register(
            new PluginMetadata(PluginId, "Invalid fixture", "tests", new Version(1, 0)),
            PluginOrigin.Native,
            "fixture",
            ["document-content", "state"],
            new InvalidContentProvider());
        registry.Seal();

        var asset = ProjectAsset.Create("fixture.bin", "application/octet-stream", [1, 2, 3]);
        var inlineId = Guid.NewGuid();
        var unavailableInlineId = Guid.NewGuid();
        var invalidBlock = new PluginBlock
        {
            PluginId = PluginId,
            TypeId = "block",
            Data = PluginPayload.EmptyObject,
            AssetIds = [asset.Id],
            RecoveryRepresentation = new PluginRecoveryRepresentation
            {
                Label = "Invalid block",
                PlainText = "Block fallback",
                PreviewAssetId = asset.Id
            }
        };
        var inlineParagraph = new ParagraphBlock
        {
            Runs =
            [
                new InlineRun
                {
                    Id = inlineId,
                    Text = string.Empty,
                    Style = new tndrft.Domain.Styling.TextStyle { Bold = true },
                    PluginContent = new PluginInlineContent
                    {
                        PluginId = PluginId,
                        TypeId = "inline",
                        Data = PluginPayload.EmptyObject,
                        AssetIds = [asset.Id],
                        RecoveryRepresentation = new PluginRecoveryRepresentation
                        {
                            Label = "Invalid inline",
                            PlainText = "Inline fallback"
                        }
                    }
                },
                new InlineRun
                {
                    Id = unavailableInlineId,
                    PluginContent = new PluginInlineContent
                    {
                        PluginId = "missing.plugin",
                        TypeId = "opaque-inline",
                        Data = PluginPayload.EmptyObject,
                        RecoveryRepresentation = new PluginRecoveryRepresentation { Label = "Unavailable inline" }
                    }
                }
            ]
        };
        var unavailableBlock = new PluginBlock
        {
            PluginId = "missing.plugin",
            TypeId = "opaque",
            Data = PluginPayload.EmptyObject,
            RecoveryRepresentation = new PluginRecoveryRepresentation { Label = "Unavailable" }
        };
        var pageNode = DocumentNode.PageNode("Page") with
        {
            Page = new PageContent { Blocks = [invalidBlock, inlineParagraph, unavailableBlock] }
        };
        var project = DocumentProject.CreateNew() with
        {
            Document = ProjectDocument.CreateNew() with
            {
                Nodes = [pageNode],
                PluginStates =
                [
                    new PluginDocumentState
                    {
                        PluginId = PluginId,
                        TypeId = "state",
                        Data = PluginPayload.EmptyObject,
                        AssetIds = [asset.Id]
                    },
                    new PluginDocumentState
                    {
                        PluginId = "missing.plugin",
                        TypeId = "opaque-state",
                        Data = PluginPayload.EmptyObject
                    }
                ],
                PluginQuarantine =
                [
                    new PluginQuarantineEntry
                    {
                        Scope = PluginQuarantineScope.Block,
                        ContentId = invalidBlock.Id,
                        PluginId = invalidBlock.PluginId,
                        TypeId = invalidBlock.TypeId,
                        SchemaVersion = invalidBlock.SchemaVersion,
                        Reason = "Previously quarantined.",
                        Data = invalidBlock.Data,
                        AssetIds = invalidBlock.AssetIds,
                        RecoveryRepresentation = invalidBlock.RecoveryRepresentation,
                        ExtensionData = invalidBlock.ExtensionData
                    }
                ]
            },
            Assets = System.Collections.Immutable.ImmutableDictionary<Guid, ProjectAsset>.Empty
                .Add(asset.Id, asset)
        };
        var repository = new PluginAwareProjectRepository(new FixedRepository(project), registry);

        var loaded = await repository.LoadAsync("fixture.tndrft");
        var blocks = loaded.Document.FindFirstPage()!.Page!.Blocks;
        var replacement = Assert.IsType<ParagraphBlock>(blocks[0]);
        var inlineRuns = Assert.IsType<ParagraphBlock>(blocks[1]).Runs;
        var inline = inlineRuns[0];

        Assert.Single(loaded.Document.PluginStates);
        Assert.Equal("missing.plugin", loaded.Document.PluginStates[0].PluginId);
        Assert.Equal("Block fallback", replacement.PlainText);
        Assert.Equal(inlineId, inline.Id);
        Assert.Equal("Inline fallback", inline.Text);
        Assert.True(inline.Style.Bold);
        Assert.Null(inline.PluginContent);
        Assert.Equal(unavailableInlineId, inlineRuns[1].Id);
        Assert.Equal("missing.plugin", inlineRuns[1].PluginContent!.PluginId);
        Assert.Same(unavailableBlock, blocks[2]);
        Assert.Equal(3, loaded.Document.PluginQuarantine.Length);
        var blockEntry = loaded.Document.PluginQuarantine.Single(
            entry => entry.Scope == PluginQuarantineScope.Block);
        var inlineEntry = loaded.Document.PluginQuarantine.Single(
            entry => entry.Scope == PluginQuarantineScope.Inline);
        var stateEntry = loaded.Document.PluginQuarantine.Single(
            entry => entry.Scope == PluginQuarantineScope.DocumentState);
        Assert.Equal(invalidBlock.Id, blockEntry.ContentId);
        Assert.Equal("Block fallback", blockEntry.RecoveryRepresentation!.PlainText);
        Assert.Single(blockEntry.AssetIds);
        Assert.Equal(asset.Id, blockEntry.AssetIds[0]);
        Assert.Equal(inlineId, inlineEntry.ContentId);
        Assert.Equal("Inline fallback", inlineEntry.RecoveryRepresentation!.PlainText);
        Assert.Null(stateEntry.ContentId);
        Assert.Contains(asset.Id, DocumentAssetReferences.Collect(loaded.Document));
        Assert.True(DocumentAssetReferences.RemoveUnreferenced(loaded).Assets.ContainsKey(asset.Id));
    }

    [Fact]
    public async Task CompleteQuarantineEntryRoundTripsThroughPersistence()
    {
        var root = Path.Combine(Path.GetTempPath(), $"tndrft-quarantine-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "quarantine.tndrft");
            var asset = ProjectAsset.Create("preview.bin", "application/octet-stream", [4, 5, 6]);
            var contentId = Guid.NewGuid();
            var project = DocumentProject.CreateNew();
            project = project with
            {
                Document = project.Document with
                {
                    PluginQuarantine =
                    [
                        new PluginQuarantineEntry
                        {
                            Scope = PluginQuarantineScope.Block,
                            ContentId = contentId,
                            PluginId = "test.plugin",
                            TypeId = "content",
                            SchemaVersion = 2,
                            Reason = "invalid fixture",
                            Data = PluginPayload.FromJson("{\"preserve\":true}"),
                            AssetIds = [asset.Id],
                            RecoveryRepresentation = new PluginRecoveryRepresentation
                            {
                                Label = "Fallback",
                                PlainText = "Preserved text",
                                PreviewAssetId = asset.Id,
                                ExtensionData = PluginPayload.FromJson("{\"fallbackFuture\":1}")
                            },
                            ExtensionData = PluginPayload.FromJson("{\"future\":2}")
                        }
                    ]
                },
                Assets = System.Collections.Immutable.ImmutableDictionary<Guid, ProjectAsset>.Empty
                    .Add(asset.Id, asset)
            };
            var repository = new ProjectPackageRepository();

            await repository.SaveAsync(path, project);
            var restored = await repository.LoadAsync(path);
            var entry = Assert.Single(restored.Document.PluginQuarantine);

            Assert.Equal(PluginQuarantineScope.Block, entry.Scope);
            Assert.Equal(contentId, entry.ContentId);
            Assert.True(entry.Data["preserve"]!.GetValue<bool>());
            Assert.Equal(asset.Id, Assert.Single(entry.AssetIds));
            Assert.Equal(asset.Id, entry.RecoveryRepresentation!.PreviewAssetId);
            Assert.Equal(1, entry.RecoveryRepresentation.ExtensionData!["fallbackFuture"]!.GetValue<int>());
            Assert.Equal(2, entry.ExtensionData!["future"]!.GetValue<int>());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static PluginQuarantineEntry QuarantineEntry(Guid contentId, string pluginId, string typeId)
        => new()
        {
            Scope = PluginQuarantineScope.Block,
            ContentId = contentId,
            PluginId = pluginId,
            TypeId = typeId,
            SchemaVersion = 1,
            Reason = "test",
            Data = PluginPayload.EmptyObject,
            AssetIds = []
        };

    private sealed class InvalidContentProvider : IHostContributionProvider
    {
        private static readonly PluginValidationResult Failure =
            PluginValidationResult.Invalid("Fixture content is invalid.");

        public void RegisterContributions(IPluginRegistry registry)
        {
            registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                "fixture.block", "block", 1,
                ValidateContent: _ => Failure));
            registry.AddInlineContent(new HostInlineContentContribution(
                "fixture.inline", "inline", 1,
                ValidateContent: _ => Failure));
            registry.AddDocumentState(new ProjectDocumentStateContribution(
                "fixture.state", "state", 1,
                ValidateState: _ => Failure));
        }
    }

    private sealed class FixedRepository(DocumentProject project) : IProjectRepository
    {
        public Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(project);

        public Task<ProjectSaveResult> SaveAsync(
            string path,
            DocumentProject value,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ProjectSaveResult(value));
    }
}
