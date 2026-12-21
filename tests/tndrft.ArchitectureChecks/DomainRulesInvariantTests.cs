using System.Collections.Immutable;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Domain.Validation;
using tndrft.Kernel;
using Xunit;

namespace tndrft.ArchitectureChecks;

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
    public void OneInlineAnnotationMayCoverMultipleRunsWhenItsIdentityAndPayloadMatch()
    {
        var annotation = PluginInlineMark.Create(
            Guid.NewGuid(),
            "test.plugin",
            "annotation",
            1,
            PluginPayload.FromJson("{\"value\":true}"));
        var project = ProjectWithBlocks(new ParagraphBlock
        {
            Runs =
            [
                InlineRun.Create(Guid.NewGuid(), "first", TextStyle.Default, marks: [annotation]),
                InlineRun.Create(Guid.NewGuid(), "second", TextStyle.Default, marks: [annotation])
            ]
        });

        var errors = DomainRules.Validate(project);

        Assert.DoesNotContain(errors, error => error.Contains("inline annotation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OneInlineAnnotationMayCoverRunsInDifferentBlocks()
    {
        var annotation = PluginInlineMark.Create(
            Guid.NewGuid(),
            "test.plugin",
            "annotation",
            1,
            PluginPayload.FromJson("{\"value\":true}"));
        var project = ProjectWithBlocks(
            new ParagraphBlock
            {
                Runs = [InlineRun.Create(Guid.NewGuid(), "first", TextStyle.Default, marks: [annotation])]
            },
            new ParagraphBlock
            {
                Runs = [InlineRun.Create(Guid.NewGuid(), "second", TextStyle.Default, marks: [annotation])]
            });

        var errors = DomainRules.Validate(project);

        Assert.DoesNotContain(errors, error => error.Contains("inline annotation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReusingAnInlineAnnotationWithDifferentPayloadIsRejected()
    {
        var annotationId = Guid.NewGuid();
        var project = ProjectWithBlocks(new ParagraphBlock
        {
            Runs =
            [
                InlineRun.Create(
                    Guid.NewGuid(),
                    "first",
                    TextStyle.Default,
                    marks:
                    [
                        PluginInlineMark.Create(annotationId, "test.plugin", "annotation", 1,
                            PluginPayload.FromJson("{\"value\":true}"))
                    ]),
                InlineRun.Create(
                    Guid.NewGuid(),
                    "second",
                    TextStyle.Default,
                    marks:
                    [
                        PluginInlineMark.Create(annotationId, "test.plugin", "annotation", 1,
                            PluginPayload.FromJson("{\"value\":false}"))
                    ])
            ]
        });

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("conflicting data", StringComparison.OrdinalIgnoreCase));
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
        var project = DocumentProject.CreateNew() with
        {
            Document = DocumentProject.CreateNew().Document with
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
        var project = DocumentProject.CreateNew() with
        {
            Document = DocumentProject.CreateNew().Document with { ExtensionData = oversized }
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
        var project = DocumentProject.CreateNew();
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
        var project = DocumentProject.CreateNew() with
        {
            Assets = ImmutableDictionary<Guid, ProjectAsset>.Empty
                .Add(firstId, ProjectAsset.FromContent(firstId, "first.bin", "application/octet-stream", new HugeAssetContent()))
                .Add(secondId, ProjectAsset.FromContent(secondId, "second.bin", "application/octet-stream", new HugeAssetContent()))
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("overflow", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MalformedDocumentStructureReportsEveryLocalInvariant()
    {
        var invalidPage = DocumentNode.PageNode(string.Empty) with
        {
            Page = new PageContent
            {
                Settings = new PageSettings
                {
                    WidthMm = double.NaN,
                    HeightMm = 0,
                    MarginLeftMm = 200,
                    MarginRightMm = 200,
                    BackgroundHex = "transparent"
                },
                Blocks = [null!]
            },
            Children = [DocumentNode.PageNode("illegal child")]
        };
        var container = DocumentNode.Chapter("container") with
        {
            Page = new PageContent(),
            Children = default
        };
        var project = DocumentProject.CreateNew() with
        {
            Document = DocumentProject.CreateNew().Document with
            {
                Title = string.Empty,
                Settings = null!,
                LastActivePageNodeId = Guid.NewGuid(),
                Nodes = [invalidPage, container]
            }
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("title", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("no settings", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("dimensions", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("margins", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("background", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("null block", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("cannot contain child", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("cannot contain page data", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("uninitialized child", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("last active page", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MalformedBlocksAndRunsAreRejectedWithoutShortCircuiting()
    {
        var missingAsset = Guid.NewGuid();
        var list = new ListBlock
        {
            StartIndex = 0,
            Items =
            [
                null!,
                new ListItemContent
                {
                    Id = Guid.Empty,
                    Style = null!,
                    Runs = default
                }
            ]
        };
        var paragraph = new ParagraphBlock
        {
            Style = new ParagraphStyle { LineSpacing = double.PositiveInfinity },
            Runs = ImmutableArray.Create(
                null!,
                new InlineRun
                {
                    Text = null!,
                    Style = null!,
                    PluginContent = new PluginInlineContent
                    {
                        PluginId = "bad plugin",
                        TypeId = string.Empty,
                        SchemaVersion = 0,
                        Data = null!,
                        AssetIds = [Guid.Empty, missingAsset],
                        RecoveryRepresentation = new PluginRecoveryRepresentation
                        {
                            Label = string.Empty,
                            PreviewAssetId = Guid.Empty
                        }
                    }
                })
        };
        var rule = new HorizontalRuleBlock { ThicknessPt = 0, ColorHex = "red" };
        var project = ProjectWithBlocks(list, paragraph, rule);

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("start index", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("null item", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("list item identifier", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("uninitialized inline", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("null entry", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("no text style", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("invalid identifier", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("schema version", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("no data", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("horizontal rule", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MalformedPluginStateQuarantineAndAssetsAreAllReported()
    {
        var missingAsset = Guid.NewGuid();
        var state = new PluginDocumentState
        {
            PluginId = "bad plugin",
            TypeId = string.Empty,
            SchemaVersion = 0,
            Data = null!,
            AssetIds = [Guid.Empty, missingAsset, missingAsset]
        };
        var quarantine = new PluginQuarantineEntry
        {
            Scope = PluginQuarantineScope.Block,
            ContentId = null,
            PluginId = "bad plugin",
            TypeId = string.Empty,
            SchemaVersion = 0,
            Reason = string.Empty,
            Data = null!,
            AssetIds = [missingAsset],
            RecoveryRepresentation = new PluginRecoveryRepresentation
            {
                Label = string.Empty,
                PreviewAssetId = missingAsset
            }
        };
        var invalidAssetId = Guid.NewGuid();
        var project = DocumentProject.CreateNew() with
        {
            Document = DocumentProject.CreateNew().Document with
            {
                PluginStates = [null!, state, state],
                PluginQuarantine = [null!, quarantine]
            },
            Assets = ImmutableDictionary<Guid, ProjectAsset>.Empty.Add(
                invalidAssetId,
                ProjectAsset.FromContent(Guid.NewGuid(), "../invalid.bin", "application/octet-stream", new HugeAssetContent()))
        };

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("state collection contains a null", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("state has invalid metadata", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("duplicate plug-in document state", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("invalid asset references", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("quarantine collection contains a null", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("invalid quarantine metadata", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("quarantine entry references a missing asset", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("invalid recovery", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("recovery references a missing asset", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("asset with invalid metadata", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("exceeds", StringComparison.OrdinalIgnoreCase));
    }

    private static DocumentProject ProjectWithBlocks(params DocumentBlock[] blocks)
    {
        var page = DocumentNode.PageNode("Page") with
        {
            Page = new PageContent { Blocks = blocks.ToImmutableArray() }
        };
        return DocumentProject.CreateNew() with
        {
            Document = ProjectDocument.CreateNew() with { Nodes = [page] }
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
