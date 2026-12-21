using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Editor;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Styling;
using tndrft.Extensibility;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class TiptapPluginContentMapperCoverageTests
{
    [Fact]
    public void RegisteredBlockAndInlineMappersPreserveOpaqueHostState()
    {
        var registry = Registry(new MappingProvider());
        var documentMapper = new TiptapDocumentMapper(registry);
        var mapper = new TiptapPluginContentMapper(registry, null, documentMapper);
        var asset = Guid.NewGuid();
        var block = PluginBlock.Create(
            "test.mapping", "block", 2,
            PluginPayload.FromJsonObject(new JsonObject
            {
                ["value"] = "before",
                ["opaque"] = new JsonObject { ["retained"] = true }
            }),
            [asset],
            PluginRecoveryRepresentation.Create("Block", "fallback"),
            PluginPayload.FromJsonObject(new JsonObject { ["host"] = 1 }));

        var node = mapper.ToPluginBlockNode(block);
        node["attrs"]!["value"] = "after";
        var restored = mapper.FromRegisteredPluginNode("mappedBlock", node)!;

        Assert.Equal(block.Id, restored.Id);
        Assert.Equal("after", restored.Data["value"]!.GetValue<string>());
        Assert.True(restored.Data["opaque"]!["retained"]!.GetValue<bool>());
        Assert.True(restored.AssetIds.SequenceEqual([asset]));
        Assert.Equal(1, restored.ExtensionData!["host"]!.GetValue<int>());

        var inline = PluginInlineContent.Create(
            "test.mapping", "inline", 2,
            PluginPayload.FromJsonObject(new JsonObject { ["value"] = "before", ["opaque"] = 7 }),
            [asset], PluginRecoveryRepresentation.Create("Inline"));
        var inlineNode = mapper.ToPluginInlineNode(inline);
        inlineNode["attrs"]!["value"] = "after";
        Assert.True(mapper.TryFromRegisteredPluginInline("mappedInline", inlineNode, out var run));
        Assert.Equal("after", run!.PluginContent!.Data["value"]!.GetValue<string>());
        Assert.Equal(7, run.PluginContent.Data["opaque"]!.GetValue<int>());
        Assert.False(mapper.TryFromRegisteredPluginInline(null, inlineNode, out _));
        Assert.False(mapper.TryFromRegisteredPluginInline("unknown", inlineNode, out _));
        Assert.Null(mapper.FromRegisteredPluginNode(null, node));
        Assert.Null(mapper.FromRegisteredPluginNode("unknown", node));
    }

    [Fact]
    public void MapperSeesContributionsRegisteredAfterEditorConstruction()
    {
        var registry = new PluginRegistry();
        var documentMapper = new TiptapDocumentMapper(registry);
        var mapper = new TiptapPluginContentMapper(registry, null, documentMapper);

        registry.Register(
            new PluginMetadata("test.late-mapping", "Late mapping", "tests", new Version(1, 0)),
            PluginOrigin.Native,
            "tests",
            ["document-content"],
            new LateMappingProvider());

        var node = new JsonObject
        {
            ["type"] = "lateMappedBlock",
            ["attrs"] = new JsonObject { ["value"] = "loaded after construction" }
        };

        var block = mapper.FromRegisteredPluginNode("lateMappedBlock", node);

        Assert.NotNull(block);
        Assert.Equal("test.late-mapping", block!.PluginId);
        Assert.Equal("late-block", block.TypeId);
        Assert.Equal("loaded after construction", block.Data["value"]!.GetValue<string>());
    }

    [Fact]
    public void GenericPluginNodesRoundTripFallbackAssetsAndExtensions()
    {
        var registry = Registry(new EmptyProvider());
        var documentMapper = new TiptapDocumentMapper(registry);
        var mapper = new TiptapPluginContentMapper(registry, null, documentMapper);
        var preview = Guid.NewGuid();
        var asset = Guid.NewGuid();
        var fallback = PluginRecoveryRepresentation.Create(
            "Fallback", "Plain", preview,
            PluginPayload.FromJsonObject(new JsonObject { ["fallbackOpaque"] = true }));
        var block = PluginBlock.Create(
            "missing.plugin", "block", 3, PluginPayload.EmptyObject,
            [asset, asset], fallback,
            PluginPayload.FromJsonObject(new JsonObject { ["extension"] = 1 }));

        var node = mapper.ToPluginBlockNode(block);
        var secondAsset = Guid.NewGuid();
        node["attrs"]!["assetIds"] = new JsonArray(
            asset.ToString("D"), asset.ToString("D"), secondAsset.ToString("D"));
        var restored = TiptapPluginContentMapper.FromPluginBlockNode(node);
        Assert.False(node["attrs"]!["available"]!.GetValue<bool>());
        Assert.True(restored.AssetIds.SequenceEqual([asset, secondAsset]));
        Assert.Equal(preview, restored.RecoveryRepresentation!.PreviewAssetId);
        Assert.True(restored.RecoveryRepresentation.ExtensionData!["fallbackOpaque"]!.GetValue<bool>());
        Assert.Equal(1, restored.ExtensionData!["extension"]!.GetValue<int>());

        var inline = PluginInlineContent.Create(
            "missing.plugin", "inline", 1, PluginPayload.EmptyObject,
            [asset], fallback);
        var inlineNode = mapper.ToPluginInlineNode(inline);
        var restoredInline = TiptapPluginContentMapper.FromPluginInlineNode(inlineNode);
        Assert.Equal(asset, restoredInline.AssetIds.Single());
        Assert.Equal("Plain", restoredInline.RecoveryRepresentation!.PlainText);
    }

    [Fact]
    public void InvalidMappedAndGenericNodesFailClosedAndReportOutboundFailures()
    {
        var errors = new Errors();
        var registry = Registry(new BrokenProvider());
        var documentMapper = new TiptapDocumentMapper(registry, errors);
        var mapper = new TiptapPluginContentMapper(registry, errors, documentMapper);
        var block = PluginBlock.Create("test.mapping", "broken", 1, PluginPayload.EmptyObject);
        Assert.Equal("pluginBlock", mapper.ToPluginBlockNode(block)["type"]!.GetValue<string>());
        Assert.Single(errors.Exceptions);

        Assert.Throws<InvalidDataException>(() =>
            TiptapPluginContentMapper.FromPluginBlockNode(new JsonObject()));
        var valid = mapper.ToPluginBlockNode(
            PluginBlock.Create("missing.plugin", "type", 1, PluginPayload.EmptyObject));
        foreach (var attribute in new[] { "blockId", "pluginId", "typeId", "schemaVersion", "data" })
        {
            var copy = valid.DeepClone().AsObject();
            copy["attrs"]!.AsObject().Remove(attribute);
            Assert.ThrowsAny<Exception>(() => TiptapPluginContentMapper.FromPluginBlockNode(copy));
        }
        var invalidGuid = valid.DeepClone().AsObject();
        invalidGuid["attrs"]!["assetIds"] = new JsonArray("not-a-guid");
        Assert.Throws<InvalidDataException>(() =>
            TiptapPluginContentMapper.FromPluginBlockNode(invalidGuid));
    }

    private static PluginRegistry Registry(IHostContributionProvider provider)
    {
        var registry = new PluginRegistry();
        registry.Register(
            new PluginMetadata("test.mapping", "Mapping", "tests", new Version(1, 0)),
            PluginOrigin.Native, "tests", ["document-content"], provider);
        return registry;
    }

    private sealed class EmptyProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry) { }
    }

    private sealed class MappingProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
        {
            registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                "test.mapping.block", "block", 2, "mappedBlock",
                ToEditorNode: block => new JsonObject
                {
                    ["type"] = "mappedBlock",
                    ["attrs"] = new JsonObject { ["value"] = block.Data["value"]?.DeepClone() }
                },
                FromEditorNode: node => PluginBlock.Create(
                    "placeholder", "placeholder", 1,
                    PluginPayload.FromJsonObject(new JsonObject
                    {
                        ["value"] = node["attrs"]?["value"]?.DeepClone()
                    }))));
            registry.AddInlineContent(new HostInlineContentContribution(
                "test.mapping.inline", "inline", 2, "mappedInline",
                ToEditorNode: content => new JsonObject
                {
                    ["type"] = "mappedInline",
                    ["attrs"] = new JsonObject { ["value"] = content.Data["value"]?.DeepClone() }
                },
                FromEditorNode: node => PluginInlineContent.Create(
                    "placeholder", "placeholder", 1,
                    PluginPayload.FromJsonObject(new JsonObject
                    {
                        ["value"] = node["attrs"]?["value"]?.DeepClone()
                    }))));
        }
    }

    private sealed class BrokenProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
            => registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                "test.mapping.broken", "broken", 1, "brokenBlock",
                ToEditorNode: _ => new JsonObject { ["type"] = "wrong" },
                FromEditorNode: _ => PluginBlock.Create(
                    "placeholder", "placeholder", 1, PluginPayload.EmptyObject)));
    }

    private sealed class LateMappingProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
            => registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                "test.late-mapping.block", "late-block", 1, "lateMappedBlock",
                ToEditorNode: block => new JsonObject
                {
                    ["type"] = "lateMappedBlock",
                    ["attrs"] = new JsonObject { ["value"] = block.Data["value"]?.DeepClone() }
                },
                FromEditorNode: node => PluginBlock.Create(
                    "placeholder", "placeholder", 1,
                    PluginPayload.FromJsonObject(new JsonObject
                    {
                        ["value"] = node["attrs"]?["value"]?.DeepClone()
                    }))));
    }

    private sealed class Errors : IErrorHandler
    {
        public List<Exception> Exceptions { get; } = [];
        public string LogsDirectory => string.Empty;
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true)
            => Exceptions.Add(exception);
    }
}
