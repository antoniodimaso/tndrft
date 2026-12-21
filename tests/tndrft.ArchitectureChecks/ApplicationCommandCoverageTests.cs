using System.Text.Json.Nodes;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Domain;
using tndrft.Domain.Assets;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class ApplicationCommandCoverageTests
{
    [Fact]
    public void PluginStateCommandValidatesIdentityAndReplacesCanonicalState()
    {
        var project = DocumentProject.CreateNew("state");
        var invalid = new UpsertPluginDocumentStateCommand("", "state", 1, new JsonObject())
            .Execute(project);
        Assert.False(invalid.Operation.Succeeded);

        var assetId = Guid.NewGuid();
        var command = new UpsertPluginDocumentStateCommand(
            "test.plugin", "state", 1, new JsonObject { ["value"] = 1 },
            [Guid.Empty, assetId, assetId]);
        var first = command.Execute(project);
        Assert.True(first.Operation.Succeeded);
        Assert.Equal([assetId], command.Changes.AssetIds);
        var replaced = new UpsertPluginDocumentStateCommand(
            "test.plugin", "state", 2, PluginPayload.FromJsonObject(new JsonObject { ["value"] = 2 }))
            .Execute(first.Project);
        var state = Assert.Single(replaced.Project.Document.PluginStates);
        Assert.Equal(2, state.SchemaVersion);
    }

    [Fact]
    public void AssetRemovalDistinguishesReferencedMissingAndRemovableAssets()
    {
        var asset = ProjectAsset.Create("data.bin", "application/octet-stream", [1]);
        var project = DocumentProject.CreateNew("assets").AddAsset(asset);
        var referenced = new UpsertPluginDocumentStateCommand(
            "test.plugin", "state", 1, PluginPayload.EmptyObject, [asset.Id]).Execute(project).Project;
        Assert.False(new RemoveUnreferencedAssetCommand(asset.Id).Execute(referenced).Operation.Succeeded);
        var removed = new RemoveUnreferencedAssetCommand(asset.Id).Execute(project);
        Assert.True(removed.Operation.Succeeded);
        Assert.False(removed.Project.Assets.ContainsKey(asset.Id));
        Assert.False(new RemoveUnreferencedAssetCommand(asset.Id).Execute(removed.Project).Operation.Succeeded);
    }
}
