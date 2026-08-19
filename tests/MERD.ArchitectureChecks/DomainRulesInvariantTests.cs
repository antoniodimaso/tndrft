using System.Collections.Immutable;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Validation;
using MERD.Kernel;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class DomainRulesInvariantTests
{
    [Fact]
    public void InlineIdentifiersParticipateInGlobalIdentityValidation()
    {
        var sharedId = Guid.NewGuid();
        var project = ProjectWithBlocks(new ParagraphBlock
        {
            Runs =
            [
                new InlineRun { Id = sharedId, Text = "first" },
                new InlineRun { Id = sharedId, Text = "second" },
                new InlineRun { Id = Guid.Empty, Text = "empty" }
            ]
        });

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("inline run identifier", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UndefinedEnumsAreRejected()
    {
        var paragraph = new ParagraphBlock
        {
            Role = (ParagraphRole)999,
            Style = new ParagraphStyle { Alignment = (ParagraphAlignment)999 }
        };
        var project = ProjectWithBlocks(paragraph);
        var page = project.Document.Nodes[0];
        project = project with
        {
            Document = project.Document with
            {
                Nodes = [page with { Kind = (DocumentNodeKind)999 }]
            }
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("node kind", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("paragraph role", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("alignment", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UninitializedCollectionsProduceValidationErrorsInsteadOfExceptions()
    {
        var project = MerdProject.CreateNew() with
        {
            Document = MerdProject.CreateNew().Document with
            {
                Nodes = default,
                PluginStates = default,
                PluginQuarantine = default
            }
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("node collection", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("state collection", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("quarantine collection", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EveryExtensionPayloadIsSizeLimited()
    {
        var oversized = PluginPayload.FromJson($"{{\"value\":\"{new string('x', DomainRules.MaxPluginDataBytes)}\"}}");
        var project = MerdProject.CreateNew() with
        {
            Document = MerdProject.CreateNew().Document with { ExtensionData = oversized }
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("document extension data", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void QuarantineMetadataAndIdentityAreValidated()
    {
        var duplicateId = Guid.NewGuid();
        var invalid = new PluginQuarantineEntry
        {
            Id = duplicateId,
            Scope = (PluginQuarantineScope)999,
            PluginId = "bad plugin id",
            TypeId = string.Empty,
            SchemaVersion = 0,
            Reason = string.Empty
        };
        var project = MerdProject.CreateNew();
        project = project with
        {
            Document = project.Document with
            {
                PluginQuarantine = [invalid, invalid with { Id = duplicateId }]
            }
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("quarantine identifier", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("quarantine metadata", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PluginAssetReferencesMustBeUniqueNonEmptyAndPresent()
    {
        var missing = Guid.NewGuid();
        var project = ProjectWithBlocks(new PluginBlock
        {
            PluginId = "test.plugin",
            TypeId = "content",
            AssetIds = [Guid.Empty, missing, missing]
        });

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("invalid asset references", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains(missing.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CumulativeAssetLengthOverflowIsReportedNotThrown()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var project = MerdProject.CreateNew() with
        {
            Assets = ImmutableDictionary<Guid, ProjectAsset>.Empty
                .Add(firstId, ProjectAsset.FromContent(firstId, "first.bin", "application/octet-stream", new HugeAssetContent()))
                .Add(secondId, ProjectAsset.FromContent(secondId, "second.bin", "application/octet-stream", new HugeAssetContent()))
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("overflow", StringComparison.OrdinalIgnoreCase));
    }

    private static MerdProject ProjectWithBlocks(params DocumentBlock[] blocks)
    {
        var page = DocumentNode.PageNode("Page") with
        {
            Page = new PageContent { Blocks = blocks.ToImmutableArray() }
        };
        return MerdProject.CreateNew() with
        {
            Document = MerdDocument.CreateNew() with { Nodes = [page] }
        };
    }

    private sealed class HugeAssetContent : IAssetContent
    {
        public long Length => long.MaxValue;
        public ContentHash Hash { get; } = new(new string('0', 64));
        public ReadOnlyMemory<byte>? TryGetMemory() => null;
        public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
