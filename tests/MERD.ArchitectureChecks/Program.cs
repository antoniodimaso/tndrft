using System.IO.Compression;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.PluginAdapters.Dictionary;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Validation;
using MERD.Editor.Contracts;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Documents;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;
using MERD.Infrastructure.Platform;
using MERD.Infrastructure.Storage;
using MERD.Presentation.Abstractions;
using MERD.Presentation.Services;
using MERD.Plugin.SDK;
using MERD.Plugin.Dictionary;
using MERD.Plugin.Lectern;
using MERD.TestPlugin;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace MERD.ArchitectureChecks;

public sealed class MerdArchitectureTests : IDisposable
{
    private static PluginPayload Payload(JsonObject value) => PluginPayload.FromJsonObject(value);

    [Fact] public void ManifestBackedOrigin() => CheckExplicitOrigin();
    [Fact] public void RegistryCollisionsAndRollback() => CheckRegistryIsolation();
    [Fact] public void RegistryOrderingAndEditorProtection() => CheckRegistryValidation();
    [Fact] public void PluginHostUsesExplicitAdapters() => CheckExplicitPluginHostAdapters();
    [Fact] public void OpaquePluginDataRoundTrip() => CheckOpaqueDataRoundTrip();
    [Fact] public void FailedContentMigrationPreservesData() => CheckMigrationFailure();
    [Fact] public void PluginContentContractsHaveNoNativeAdapters() => CheckPluginContentContractBoundary();
    [Fact] public void PluginSdkHasOnlyTypedHostNeutralCapabilities() => CheckPluginSdkBoundary();
    [Fact] public void DictionaryIndexUsesCanonicalPluginPayloads() => CheckDictionarySdkIndex();
    [Fact] public void PluginRequirementInventory() => CheckPluginRequirements();
    [Fact] public Task ExternalPackageDiscovery() => CheckExternalPackageDiscovery();
    [Fact] public Task InvalidPluginPackagesAreIsolated() => CheckInvalidPluginPackages();
    [Fact] public Task PluginCompatibilityAndDisableSettings() => CheckPluginCompatibilityAndSettings();
    [Fact] public Task PluginInitializationRollback() => CheckPluginInitializationRollback();
    [Fact] public Task PluginContextCapabilitiesAreDisposedOnce() => CheckPluginContextDisposal();
    [Fact] public Task MissingPluginAndDirectoryRecovery() => CheckPluginDirectoryRecovery();
    [Fact] public void LegacyArchivesAreRejected() => CheckLegacyArchiveRejection();
    [Fact] public void LecternSdkStatePreservesExtensionsAndAssetBindings() => CheckLecternSdkStateBoundary();
    [Fact] public void PackageRoundTripWithoutPlugin() => CheckPackageRoundTrip();
    [Fact] public void CanonicalDocumentSmokeTest() => CheckCanonicalDocumentSmokeTest();
    [Fact] public void RevisionCompactionIsAtomicAndSemantic() => CheckRevisionCompaction();
    [Fact] public void RevisionPersistenceAndAssetStorageAreInternal() => CheckStorageBoundaries();
    [Fact] public void PackageWriterLimits() => CheckPackageWriterLimits();
    [Fact] public Task CorruptPackagesAreRejectedDeterministically() => CheckCorruptPackages();
    [Fact] public Task FuzzedPackagesAreRejectedWithoutEscapingSafetyLimits() => CheckFuzzedPackages();
    [Fact] public void DomainNumericValidation() => CheckDomainNumericValidation();
    [Fact] public void DomainPublicApiCannotConstructOrMutateState() => CheckDomainConstructionBoundary();
    [Fact] public void DocumentCommandsRefreshSessionIndex() => CheckDocumentCommandBoundary();
    [Fact] public void FailedDocumentCommandsAreAtomic() => CheckFailedDocumentCommandRollback();
    [Fact] public void StaleDocumentCommandsAreRejected() => CheckDocumentRevisionConflict();
    [Fact] public void PageSelectionDoesNotChangeDocumentRevision() => CheckSelectionRevisionIndependence();
    [Fact] public void DocumentIndexTracksAndSharesRevisions() => CheckRevisionAwareDocumentIndex();
    [Fact] public void DocumentSnapshotIsDetachedAndReadOnly() => CheckDocumentSnapshotBoundary();
    [Fact] public void DrawingLimitsAreEnforced() => CheckDrawingLimits();
    [Fact] public void PluginIdentifiersAreFilesystemSafe() => CheckPluginIdentifierPolicy();
    [Fact] public void PluginQuarantineRoundTrips() => CheckPluginQuarantineRoundTrip();
    [Fact] public void ImportValidationBeforeSessionReplacement() => CheckImportValidation();
    [Fact] public void AssetPreparationIsTransactional() => CheckAssetPreparation();
    [Fact] public void PageScopedAssetInventory() => CheckPageScopedAssets();
    [Fact] public void DocumentRecoveryLifecycle() => CheckDocumentRecoveryLifecycle();
    [Fact] public void FailedSavePreservesLiveSession() => CheckFailedSavePreservesSession();
    [Fact] public void ConcurrentEditsRemainDirtyAfterSave() => CheckConcurrentEditDuringSave();
    [Fact] public void LatestNavigationRequestWins() => CheckLatestNavigationWins();
    [Fact] public void OperationCancellationIsPreserved() => CheckCancellationPropagation();
    [Fact] public void ExportUsesAnIsolatedSnapshot() => CheckExportSnapshotIsolation();
    [Fact] public void SnapshotsShareImmutableAssets() => CheckSnapshotAssetSharing();
    [Fact] public Task AssetsExposeStreamingContent() => CheckAssetStreamingContent();
    [Fact] public void PluginAssetReferencesAreExplicit() => CheckExplicitPluginAssetReferences();
    [Fact] public void DiagnosticLogsAreStructuredAndRedacted() => CheckDiagnosticLogging();
    [Fact] public void CommonMarkImportAndExportLimitations() => CheckMarkdownInterchange();
    [Fact] public void EditorLoadPayloadExcludesAssetBytes() => CheckEditorLoadPayloadExcludesAssets();
    [Fact] public void EditorMappingRejectsLossyContent() => CheckEditorMappingRejectsLossyContent();
    [Fact] public void EditorListsRejectBlockContentWithoutBreakingTheBridge() => CheckEditorListsRejectBlockContent();
    [Fact] public void EditorListIdentifiersRemainStable() => CheckEditorListIdentifiers();
    [Fact] public void EditorInlineIdentifiersRemainStable() => CheckEditorInlineIdentifiers();
    [Fact] public void DictionaryDefinitionEditorRoundTripRemainsReadable() => CheckDictionaryDefinitionEditorRoundTrip();
    [Fact] public void DictionaryEditorMessagesAreTypedAndPageScoped() => CheckDictionaryEditorMessageContract();
    [Fact] public void PluginPanelLifetimeIsExplicit() => CheckPluginPanelLifetime();
    [Fact] public void EditorCommandsUseAValidatedSchema() => CheckEditorCommandSchema();
    [Fact] public void EditorIncrementalUpdatesUseAValidatedSchema() => CheckEditorIncrementalUpdateSchema();
    [Fact] public void EditorQueueAppliesBackpressureAndRecoveryPolicy() => CheckEditorQueuePolicy();
    [Fact] public void EditorGatewayOwnsPageStateAndTasksExplicitly() => CheckEditorGatewayResponsibilities();
    [Fact] public void EditorSnapshotTransfersAreBounded() => CheckEditorSnapshotTransfers();
    [Fact] public void AtomicExportWithSidecarArtifacts() => CheckAtomicSidecarExport();
    [Fact] public void PdfExportUsesBundledFonts() => CheckPortablePdfExport();
    [Fact] public void ProjectDependencyBoundaries() => CheckProjectBoundaries();
    [Fact] public void EditorPluginOwnershipBoundaries() => CheckEditorPluginOwnership();

    public void Dispose() => TestDirectories.Cleanup();

    static void CheckExplicitOrigin()
    {
        var registry = new MerdPluginRegistry();
        Register(registry, "test.origin", new EmptyProvider(), MerdPluginOrigin.Native);
        Assert(registry.Plugins.Single().Origin == MerdPluginOrigin.Native,
            "Origin must come from discovery, not author or folder naming.");
    }

    static void CheckDomainConstructionBoundary()
    {
        var domainAssembly = typeof(MerdProject).Assembly;
        var exportedStateTypes = domainAssembly.GetExportedTypes()
            .Where(type => type.IsClass && type.Namespace?.StartsWith("MERD.Domain", StringComparison.Ordinal) == true)
            .ToArray();

        var mutableProperties = exportedStateTypes
            .SelectMany(type => type.GetProperties()
                .Where(property => property.SetMethod?.IsPublic == true)
                .Select(property => $"{type.FullName}.{property.Name}"))
            .ToArray();
        Assert(mutableProperties.Length == 0,
            $"Domain state exposes public mutation: {string.Join(", ", mutableProperties)}");

        var publicParameterlessConstructors = exportedStateTypes
            .Where(type => !type.IsAbstract && type != typeof(ProjectAsset))
            .Where(type => type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => type.FullName)
            .ToArray();
        Assert(publicParameterlessConstructors.Length == 0,
            $"Domain state can be constructed without invariant validation: {string.Join(", ", publicParameterlessConstructors)}");

        Assert(typeof(MerdDocument).GetProperty("FormatVersion") is null,
            "Persistence format versions must not leak into the Domain model.");
    }

    static void CheckRegistryIsolation()
    {
        var registry = new MerdPluginRegistry();
        Register(registry, "test.first", new CommandProvider("duplicate.command", 10));
        AssertThrows<InvalidOperationException>(
            () => Register(registry, "test.second", new CommandProvider("duplicate.command", 20)),
            "Duplicate contributions must fail.");
        Assert(registry.Commands.Count == 1, "A failed registration changed prior contributions.");

        var failing = new MerdPluginRegistry();
        AssertThrows<InvalidOperationException>(
            () => Register(failing, "test.failing", new ThrowingContributionProvider()),
            "A throwing contribution provider must fail.");
        Assert(failing.Commands.Count == 0 && failing.Plugins.Single().State == MerdPluginState.Failed,
            "Failed contributions were not rolled back.");
    }

    static void CheckSelectionRevisionIndependence()
    {
        var first = DocumentNode.PageNode("First");
        var second = DocumentNode.PageNode("Second");
        var session = new DocumentSession(new FixedClock(DateTimeOffset.UtcNow));
        session.LoadDocument(new MerdProject
        {
            Document = new MerdDocument { Nodes = [first, second] }
        }, path: null, isDirty: false);
        var revision = session.ChangeVersion;
        var index = session.Index;

        var selected = session.SelectPage(second.Id);

        Assert(selected.Succeeded && session.CurrentPageNodeId == second.Id,
            "A page present in the current document could not be selected.");
        Assert(session.ChangeVersion == revision && ReferenceEquals(session.Index, index) && !session.IsDirty,
            "UI page selection changed the document revision, index or dirty state.");
        Assert(typeof(SelectPluginPageRequest).GetProperty("ExpectedRevision") is null,
            "Navigation requests must not carry a stale document revision precondition.");
    }

    static void CheckRegistryValidation()
    {
        var declarations = new MerdPluginRegistry();
        AssertThrows<InvalidOperationException>(
            () => declarations.Register(
                new MerdPluginMetadata("test.undeclared", "test.undeclared", "architecture-checks", new Version(1, 0)),
                MerdPluginOrigin.External,
                "test-package",
                ["menus"],
                new CommandProvider("undeclared.command", 1)),
            "A plug-in must not provide a capability omitted from its manifest.");

        var ordered = new MerdPluginRegistry();
        Register(ordered, "test.order", new OrderedProvider());
        ordered.Seal();
        Assert(ordered.Commands.Select(item => item.Contribution.Id).SequenceEqual(["command.a", "command.b"]),
            "Contribution ordering is not deterministic.");

        var collisions = new MerdPluginRegistry();
        Register(collisions, "test.node.one", new EditorNodeProvider("node.one", "sameNode"));
        AssertThrows<InvalidOperationException>(
            () => Register(collisions, "test.node.two", new EditorNodeProvider("node.two", "sameNode")),
            "Duplicate editor node types must fail.");

        var reserved = new MerdPluginRegistry();
        AssertThrows<InvalidOperationException>(
            () => Register(reserved, "test.reserved", new EditorNodeProvider("reserved", "paragraph")),
            "Plug-ins must not replace structural editor nodes.");

        var fileDrops = new MerdPluginRegistry();
        Register(fileDrops, "test.drop.one", new FileDropProvider("drop.one", ".fixture"));
        AssertThrows<InvalidOperationException>(
            () => Register(fileDrops, "test.drop.two", new FileDropProvider("drop.two", ".FIXTURE")),
            "Two plug-ins must not claim the same dropped-file extension.");
    }

    static void CheckExplicitPluginHostAdapters()
    {
        Assert(typeof(PluginHostAdapters).GetProperties().Select(property => property.PropertyType).All(type =>
                type != typeof(IServiceProvider) && type.Name != "MerdHostContext"),
            "The plug-in host boundary still exposes a service locator.");
    }

    static void CheckOpaqueDataRoundTrip()
    {
        var root = CreateTemporaryDirectory("opaque-payload");
        var path = Path.Combine(root, "opaque.merd");
        var block = new PluginBlock
        {
            PluginId = "com.example.flowchart",
            TypeId = "flowchart",
            SchemaVersion = 3,
            Data = Payload(new JsonObject
            {
                ["nodes"] = new JsonArray(new JsonObject { ["id"] = "a", ["future"] = 42 }),
                ["unknown"] = new JsonObject { ["enabled"] = true }
            }),
            Fallback = new PluginContentFallback
            {
                Label = "Flowchart",
                PlainText = "A -> B",
                ExtensionData = Payload(new JsonObject
                {
                    ["futureFallback"] = new JsonObject { ["mode"] = "preview" }
                })
            },
            ExtensionData = Payload(new JsonObject
            {
                ["futureMetadata"] = new JsonObject { ["enabled"] = true }
            })
        };
        var inline = new InlineRun
        {
            PluginContent = new PluginInlineContent
            {
                PluginId = "com.example.citation",
                TypeId = "citation",
                SchemaVersion = 2,
                Data = Payload(new JsonObject { ["future"] = new JsonArray(1, 2, 3) })
            }
        };
        var page = WithBlocks(DocumentNode.PageNode("Opaque payloads"),
        [
            block,
            new ParagraphBlock { Runs = [inline] }
        ]);
        var project = new MerdProject
        {
            Document = new MerdDocument { Nodes = [page] }
        };
        var repository = new MerdPackageRepository();
        repository.SaveAsync(path, project).GetAwaiter().GetResult();
        var restoredPage = repository.LoadAsync(path).GetAwaiter().GetResult().Document.FindFirstPage()!.Page!;
        var restored = restoredPage.Blocks.OfType<PluginBlock>().Single();
        var restoredInline = restoredPage.Blocks.OfType<ParagraphBlock>().Single().Runs.Single();

        Assert(JsonNode.DeepEquals(block.Data.ToJsonObject(), restored.Data.ToJsonObject()),
            "Opaque block data changed.");
        Assert(restored.ExtensionData?.ContainsKey("futureMetadata") == true
            && restored.Fallback?.ExtensionData?.ContainsKey("futureFallback") == true,
            "Unknown block metadata changed.");
        Assert(JsonNode.DeepEquals(inline.PluginContent.Data.ToJsonObject(),
            restoredInline.PluginContent!.Data.ToJsonObject()),
            "Opaque inline data changed.");
    }

    static void CheckMigrationFailure()
    {
        var plugin = new PluginBlock
        {
            PluginId = "test.migration",
            TypeId = "block",
            SchemaVersion = 1,
            Data = Payload(new JsonObject { ["preserve"] = 42 })
        };
        var page = WithBlocks(DocumentNode.PageNode("Page"), plugin);
        var project = new MerdProject { Document = new MerdDocument { Nodes = [page] } };
        var registry = new MerdPluginRegistry();
        Register(registry, "test.migration", new MigrationProvider());
        registry.Seal();
        PluginContentMigration.Apply(project, registry);
        Assert(plugin.SchemaVersion == 1 && plugin.Data["preserve"]?.GetValue<int>() == 42,
            "Failed migration changed opaque data.");
    }

    static void CheckPluginContentContractBoundary()
    {
        var names = typeof(MerdDocumentBlockContribution).GetProperties()
            .Concat(typeof(MerdInlineContentContribution).GetProperties())
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert(!names.Any(name => name.Contains("Native", StringComparison.Ordinal)),
            "Plug-in content contracts still expose native Domain compatibility adapters.");
        var domain = typeof(DocumentBlock).Assembly;
        Assert(new[] { "MathBlock", "ImageBlock", "DrawingBlock", "DefinitionBlock" }
                .All(name => domain.GetType($"MERD.Domain.Blocks.{name}") is null),
            "The Domain still exposes a built-in class for plug-in-owned content.");
        Assert(domain.GetTypes().SelectMany(type => type.GetCustomAttributesData()
                    .Concat(type.GetProperties().SelectMany(property => property.GetCustomAttributesData())))
                .All(attribute => attribute.AttributeType.Namespace != "System.Text.Json.Serialization"),
            "Persistence attributes leaked back into the Domain model.");
    }

    static void CheckPluginRequirements()
    {
        var page = WithBlocks(DocumentNode.PageNode("Page"),
        [
            new PluginBlock { PluginId = "com.example.block", TypeId = "diagram", SchemaVersion = 2 },
        new ParagraphBlock
        {
            Runs = [new InlineRun
            {
                PluginContent = new PluginInlineContent
                {
                    PluginId = "com.example.inline", TypeId = "citation", SchemaVersion = 3
                }
            }]
        }
        ]);
        var document = new MerdDocument
        {
            Nodes = [page],
            PluginStates =
            [
                new PluginDocumentState
            {
                PluginId = "com.example.state", TypeId = "workspace", SchemaVersion = 4,
                Data = Payload(new JsonObject { ["future"] = true })
            }
            ]
        };
        var requirements = DocumentPluginReferences.Collect(document);
        Assert(requirements.Count == 3
            && requirements.Any(item => item.Scope == PluginDataScope.Block)
            && requirements.Any(item => item.Scope == PluginDataScope.Inline)
            && requirements.Any(item => item.Scope == PluginDataScope.DocumentState),
            "Block, inline, and document-state requirements were not collected.");
    }

    static async Task CheckExternalPackageDiscovery()
    {
        var root = CreateTemporaryDirectory("merd-external-plugin");
        try
        {
            WriteTestPluginPackage(root, "valid", "test.external", typeof(ValidTestPlugin));
            var store = new MemoryPluginSettingsStore();
            var errors = new List<Exception>();
            await using (var discoveryLoader = new MerdPluginLoader())
            using (var discovery = await LoadAsync(discoveryLoader, root, new MerdPluginRegistry(), store, errors))
            {
                Assert(discovery.Entries.Single().State == MerdPluginState.Disabled,
                    "An untrusted external package activated by default.");
                await discovery.SetEnabledAsync("test.external", true);
            }

            errors.Clear();
            var registry = new MerdPluginRegistry();
            await using var loader = new MerdPluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(errors.Count == 0 && catalog.Entries.Single().State == MerdPluginState.Active,
                errors.FirstOrDefault()?.ToString() ?? "Explicitly trusted external package did not activate.");
            registry.Seal();
            Assert(registry.TryGetCommand("test.fixture.command", out _), "External contribution is missing.");

            File.AppendAllText(Path.Combine(root, "valid", "plugin.json"), Environment.NewLine);
            await using var changedLoader = new MerdPluginLoader();
            using var changed = await LoadAsync(changedLoader, root, new MerdPluginRegistry(), store, []);
            Assert(changed.Entries.Single().State == MerdPluginState.Disabled,
                "A changed external package retained trust without confirmation.");
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static async Task CheckInvalidPluginPackages()
    {
        var root = CreateTemporaryDirectory("merd-invalid-plugins");
        try
        {
            var invalid = Path.Combine(root, "a-invalid-manifest");
            Directory.CreateDirectory(invalid);
            File.WriteAllText(Path.Combine(invalid, "plugin.json"), "{ invalid");
            Directory.CreateDirectory(Path.Combine(root, "b-missing-manifest"));
            WriteTestPluginPackage(root, "c-missing-assembly", "test.missing-assembly", typeof(ValidTestPlugin), false);
            WriteTestPluginPackage(root, "d-missing-entry", "test.missing-entry", typeof(ValidTestPlugin), entryType: "Missing.Type");
            var store = new MemoryPluginSettingsStore();
            var errors = new List<Exception>();
            await using (var discoveryLoader = new MerdPluginLoader())
            using (var discovery = await LoadAsync(discoveryLoader, root, new MerdPluginRegistry(), store, errors))
            {
                await discovery.SetEnabledAsync("test.missing-assembly", true);
                await discovery.SetEnabledAsync("test.missing-entry", true);
            }
            var registry = new MerdPluginRegistry();
            await using var loader = new MerdPluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(errors.Count >= 4, "Invalid packages were not all logged.");
            Assert(catalog.Entries.Count == 2 && catalog.Entries.All(item => item.State == MerdPluginState.Failed),
                "Loadable manifests with invalid entry assemblies/types were not recorded as failed.");
            registry.Seal();
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static async Task CheckPluginCompatibilityAndSettings()
    {
        var root = CreateTemporaryDirectory("merd-plugin-settings");
        try
        {
            WriteTestPluginPackage(root, "a-active", "test.duplicate", typeof(ValidTestPlugin));
            WriteTestPluginPackage(root, "b-duplicate", "test.duplicate", typeof(ValidTestPlugin));
            WriteTestPluginPackage(root, "c-incompatible", "test.incompatible", typeof(ValidTestPlugin), minimumMerdVersion: "99.0.0");
            WriteTestPluginPackage(root, "d-disabled", "test.disabled", typeof(ValidTestPlugin));
            var store = new MemoryPluginSettingsStore(new MerdPluginSettings
            {
                Enabled = new Dictionary<string, bool>(StringComparer.Ordinal) { ["test.disabled"] = false }
            });
            var registry = new MerdPluginRegistry();
            var errors = new List<Exception>();
            await using var loader = new MerdPluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.incompatible").State == MerdPluginState.Incompatible,
                "Incompatible plug-in was not isolated.");
            Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.disabled").State == MerdPluginState.Disabled,
                "Disabled plug-in was activated.");
            Assert(catalog.Entries.Count(item => item.Metadata.Id == "test.duplicate") == 1 && errors.Count >= 2,
                "Duplicate identifier was not rejected and logged.");
            await catalog.SetEnabledAsync("test.disabled", true);
            Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.disabled").RestartRequired,
                "Configuration change took effect without restart.");
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static async Task CheckPluginInitializationRollback()
    {
        var root = CreateTemporaryDirectory("merd-plugin-init");
        try
        {
            WriteTestPluginPackage(root, "failing", "test.lifecycle", typeof(FailingLifecyclePlugin));
            var store = new MemoryPluginSettingsStore();
            var errors = new List<Exception>();
            await using (var discoveryLoader = new MerdPluginLoader())
            using (var discovery = await LoadAsync(discoveryLoader, root, new MerdPluginRegistry(), store, errors))
            {
                await discovery.SetEnabledAsync("test.lifecycle", true);
            }
            errors.Clear();
            var registry = new MerdPluginRegistry();
            await using var loader = new MerdPluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(catalog.Entries.Single().State == MerdPluginState.Failed && registry.Commands.Count == 0,
                "Initialization failure did not roll back contributions.");
            Assert(errors.Count == 1, "Initialization failure was not logged exactly once.");
            registry.Seal();
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static async Task CheckPluginContextDisposal()
    {
        var root = CreateTemporaryDirectory("merd-plugin-context-disposal");
        try
        {
            WriteTestPluginPackage(root, "sdk", "test.sdk-context", typeof(SdkTestPlugin), origin: "native");
            var tracker = new TrackingPluginCapabilities();
            var loader = new MerdPluginLoader();
            using var catalog = await loader.LoadAsync(
                [new MerdPluginSource(root, MerdPluginOrigin.Native)],
                new Version(0, 4, 0), new MerdPluginRegistry(), TestHostAdapters(),
                new MemoryPluginSettingsStore(), pluginContextFactory: id => new PluginContext(
                    id, tracker, tracker, tracker, tracker, tracker, tracker, tracker, CancellationToken.None));
            await loader.DisposeAsync();
            Assert(tracker.DisposeCount == 1,
                "Shared plug-in context capabilities were leaked or disposed more than once.");
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static async Task CheckPluginDirectoryRecovery()
    {
        var root = CreateTemporaryDirectory("merd-plugin-directories");
        try
        {
            var missing = Path.Combine(root, "created");
            var invalidDirectory = Path.Combine(root, "a-file");
            File.WriteAllText(invalidDirectory, "file");
            var errors = new List<Exception>();
            await using var loader = new MerdPluginLoader();
            using var catalog = await loader.LoadAsync(
                    [
                        new MerdPluginSource(missing, MerdPluginOrigin.External, true),
                    new MerdPluginSource(invalidDirectory, MerdPluginOrigin.External, true)
                    ],
                    new Version(0, 4, 0),
                    new MerdPluginRegistry(),
                    TestHostAdapters(),
                    new MemoryPluginSettingsStore(new MerdPluginSettings
                    {
                        Enabled = new Dictionary<string, bool>(StringComparer.Ordinal) { ["test.removed"] = true }
                    }),
                    (exception, _) => errors.Add(exception));
            Assert(Directory.Exists(missing) && catalog.Entries.Count == 0,
                "Missing directory was not created safely.");
            Assert(errors.Count >= 2, "Directory error or removed plug-in was not logged.");
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static void CheckLegacyArchiveRejection()
    {
        var root = CreateTemporaryDirectory("merd-v4");
        var path = Path.Combine(root, "legacy.merd");
        try
        {
            var document = MerdDocument.CreateNew("Legacy");
            var json = JsonSerializer.SerializeToNode(document, JsonOptions())!.AsObject();
            json["nodes"]![0]!["children"]![0]!["page"]!["blocks"]![0]!["$type"] = "paragraph";
            json["formatVersion"] = 4;
            json.Remove("pluginStates");
            json["lectern"] = new JsonObject
            {
                ["pdfPath"] = "legacy.pdf",
                ["pdfFileName"] = "legacy.pdf",
                ["pageNumber"] = 3,
                ["pageOffsetRatio"] = 0.25,
                ["zoomPercent"] = 125,
                ["futureLecternProperty"] = new JsonObject { ["preserve"] = true }
            };
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                WriteJsonEntry(archive, "document.json", json);
                WriteJsonEntry(archive, "manifest.json", new JsonObject
                {
                    ["format"] = "merd-document",
                    ["version"] = 4,
                    ["documentId"] = document.Id,
                    ["title"] = document.Title,
                    ["documentEntry"] = "document.json",
                    ["savedUtc"] = DateTimeOffset.UtcNow,
                    ["assets"] = new JsonArray(),
                    ["plugins"] = new JsonArray()
                });
            }
            var repository = new MerdPackageRepository();
            var rejected = false;
            try
            {
                repository.LoadAsync(path).GetAwaiter().GetResult();
            }
            catch (InvalidDataException exception) when (exception.Message.Contains("unsupported legacy archive layout", StringComparison.Ordinal))
            {
                rejected = true;
            }
            Assert(rejected, "Legacy archive layouts were not rejected explicitly.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckLecternSdkStateBoundary()
    {
        var assetId = Guid.NewGuid();
        var payload = PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(new
        {
            pdfAssetId = assetId.ToString("D"), pdfFileName = "notes.pdf", pageNumber = 4,
            pageOffsetRatio = 0.4, zoomPercent = 125, future = new { keep = true }
        }));
        var state = LecternStateCodec.Decode(payload);
        var encoded = LecternStateCodec.Encode(state);
        Assert(encoded["future"]?["keep"]?.GetValue<bool>() == true,
            "The SDK Lectern codec discarded an unknown state field.");
        Assert(LecternStateCodec.Validate(new PluginStateValue(encoded, [assetId])).IsDefaultOrEmpty,
            "A valid Lectern asset binding was rejected.");
        Assert(!LecternStateCodec.Validate(new PluginStateValue(encoded, [])).IsDefaultOrEmpty,
            "A mismatched Lectern asset binding was accepted.");
    }

    static void CheckPluginSdkBoundary()
    {
        var root = FindRepositoryRoot();
        var projectFile = File.ReadAllText(Path.Combine(root, "src", "MERD.Plugin.SDK", "MERD.Plugin.SDK.csproj"));
        Assert(!projectFile.Contains("MERD.Domain", StringComparison.OrdinalIgnoreCase)
               && !projectFile.Contains("MERD.Application", StringComparison.OrdinalIgnoreCase)
               && !projectFile.Contains("Avalonia", StringComparison.OrdinalIgnoreCase)
               && projectFile.Contains("MERD.Kernel", StringComparison.OrdinalIgnoreCase),
            "The plug-in SDK depends on an application or UI project.");

        var domainProject = File.ReadAllText(Path.Combine(root, "src", "MERD.Domain", "MERD.Domain.csproj"));
        Assert(domainProject.Contains("MERD.Kernel", StringComparison.OrdinalIgnoreCase)
               && !domainProject.Contains("MERD.Plugin.SDK", StringComparison.OrdinalIgnoreCase),
            "The Domain does not depend exclusively on the neutral Kernel.");

        var sdk = typeof(PluginContext).Assembly;
        Assert(sdk.GetReferencedAssemblies().All(reference =>
                !reference.Name!.StartsWith("MERD.", StringComparison.Ordinal)
                || reference.Name is "MERD.Plugin.SDK" or "MERD.Kernel"),
            "The plug-in SDK references another MERD layer.");
        Assert(typeof(PluginContext).GetProperties().All(property => property.PropertyType != typeof(IServiceProvider))
               && typeof(PluginDocumentRequest).IsAbstract
               && typeof(PluginEditorRequest).IsAbstract,
            "The plug-in SDK exposed a service locator or untyped command dictionary.");
    }

    static void CheckDictionarySdkIndex()
    {
        static PluginContentSnapshot Definition(string term, string text) => new(
            Guid.NewGuid(), "antoniodim.merd.dictionary", "definition", 1,
            PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(new
            {
                term,
                blocks = new[] { new { type = "paragraph", runs = new[] { new { text } } } }
            })), [], Inline: false);
        var page = new PluginDocumentNodeSnapshot(
            Guid.NewGuid(), "Dictionary page", PluginDocumentNodeKind.Page, Guid.NewGuid(),
            [Definition("Alpha", "First definition"), Definition("Beta", "Second definition")], []);
        var snapshot = new PluginDocumentSnapshot(
            Guid.NewGuid(), "Dictionary", 1, page.NodeId, [page], []);
        var entries = MERD.Plugin.Dictionary.DictionaryContentIndex.Build(snapshot);
        Assert(entries.Count == 2
               && entries.Any(entry => entry.Term == "Alpha" && entry.DefinitionText == "First definition")
               && entries.Any(entry => entry.Term == "Beta" && entry.DefinitionText == "Second definition"),
            "The SDK dictionary index lost definitions wrapped in canonical plug-in payloads.");
    }

    static void CheckPackageRoundTrip()
    {
        var root = CreateTemporaryDirectory("merd-package");
        var path = Path.Combine(root, "roundtrip.merd");
        try
        {
            var opaque = new JsonObject { ["future"] = new JsonObject { ["value"] = 42 } };
            var page = WithBlocks(DocumentNode.PageNode("Page"),
            [
                new PluginBlock
            {
                PluginId = "com.example.unknown", TypeId = "diagram", SchemaVersion = 7,
                Data = Payload(opaque.DeepClone().AsObject()),
                Fallback = new PluginContentFallback { Label = "Diagram", PlainText = "A -> B" }
            }
            ]);
            var project = new MerdProject
            {
                Document = new MerdDocument
                {
                    Nodes = [page],
                    PluginStates =
                    [
                        new PluginDocumentState
                    {
                        PluginId = "com.example.unknown", TypeId = "workspace", SchemaVersion = 3,
                        Data = Payload(opaque.DeepClone().AsObject())
                    }
                    ]
                }
            };
            var sharedBytes = new byte[] { 1, 2, 3, 4, 5 };
            var firstAsset = ProjectAsset.Create(Guid.NewGuid(), "first.bin", "application/octet-stream", sharedBytes);
            var secondAsset = ProjectAsset.Create(Guid.NewGuid(), "second.bin", "application/octet-stream", sharedBytes);
            project = project with
            {
                Assets = project.Assets.Add(firstAsset.Id, firstAsset).Add(secondAsset.Id, secondAsset)
            };
            var repository = new MerdPackageRepository();
            repository.SaveAsync(path, project).GetAwaiter().GetResult();
            var revisionStore = new MerdZipRevisionStore();
            var firstIndex = revisionStore.TryOpenLatestAsync(path).GetAwaiter().GetResult()
                ?? throw new InvalidOperationException("The package was not written using revisioned storage.");
            var firstEntries = revisionStore.ListEntriesAsync(path, firstIndex).GetAwaiter().GetResult();
            var manifestName = $"revisions/{firstIndex.Latest.RevisionId:N}/manifest.json";
            var manifest = JsonNode.Parse(revisionStore.ReadEntryAsync(
                path, firstIndex, manifestName, 1024 * 1024).GetAwaiter().GetResult())!.AsObject();
            Assert(!manifest.ContainsKey("originalPath"),
                "The package manifest disclosed the local save path.");
            Assert(firstEntries.Count(entry => entry.StartsWith("blobs/sha256/", StringComparison.Ordinal)) == 1,
                "Content-identical logical assets were written as duplicate blobs.");
            var loaded = repository.LoadAsync(path).GetAwaiter().GetResult();
            Assert(JsonNode.DeepEquals(opaque, loaded.Document.FindFirstPage()!.Page!.Blocks.OfType<PluginBlock>().Single().Data.ToJsonObject())
                && JsonNode.DeepEquals(opaque, loaded.Document.PluginStates.Single().Data.ToJsonObject()),
                "Unknown plug-in data changed after package load.");
            Assert(loaded.Assets.Count == 2
                && ReadAssetBytes(loaded.Assets[firstAsset.Id]).AsSpan().SequenceEqual(sharedBytes)
                && ReadAssetBytes(loaded.Assets[secondAsset.Id]).AsSpan().SequenceEqual(sharedBytes),
                "Content-addressed assets did not preserve their logical identifiers.");
            Assert(loaded.Assets.Values.All(asset => asset.Content.TryGetMemory() is null),
                "Loading a package eagerly materialized its ZIP assets.");
            repository.SaveAsync(path, loaded).GetAwaiter().GetResult();
            var secondIndex = revisionStore.TryOpenLatestAsync(path).GetAwaiter().GetResult()!;
            var secondEntries = revisionStore.ListEntriesAsync(path, secondIndex).GetAwaiter().GetResult();
            Assert(secondIndex.Segments.Count == 2
                   && secondEntries.Count(entry => entry.StartsWith("blobs/sha256/", StringComparison.Ordinal)) == 1,
                "Saving an unchanged asset rewrote its content-addressed blob.");
            var reopened = repository.LoadAsync(path).GetAwaiter().GetResult();
            Assert(JsonNode.DeepEquals(opaque, reopened.Document.PluginStates.Single().Data.ToJsonObject()),
                "Unknown plug-in state changed after package re-save.");

            using (var tail = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                tail.Write(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xDE, 0xAD, 0xBE, 0xEF });
            var recovered = repository.LoadAsync(path).GetAwaiter().GetResult();
            Assert(recovered.Document.Id == project.Document.Id,
                "An incomplete append prevented recovery of the latest committed revision.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckPackageWriterLimits()
    {
        var root = CreateTemporaryDirectory("merd-package-limits");
        try
        {
            var project = MerdProject.CreateNew("Limits");
            var assets = project.Assets.ToBuilder();
            for (var index = 0; index <= DomainRules.MaxAssets; index++)
            {
                var id = Guid.NewGuid();
                assets.Add(id, ProjectAsset.Create(
                    id,
                    $"asset-{index}.bin",
                    "application/octet-stream",
                    []));
            }
            project = project with { Assets = assets.ToImmutable() };
            AssertThrows<InvalidDataException>(
                () => new MerdPackageRepository().SaveAsync(Path.Combine(root, "too-many.merd"), project).GetAwaiter().GetResult(),
                "The writer accepted a project that exceeds the reader's package-entry limits.");
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task CheckCorruptPackages()
    {
        var root = CreateTemporaryDirectory("merd-corrupt-packages");
        try
        {
            var random = new Random(19770327);
            var repository = new MerdPackageRepository();
            for (var index = 0; index < 32; index++)
            {
                var data = new byte[index * 37];
                random.NextBytes(data);
                var path = Path.Combine(root, $"corrupt-{index:D2}.merd");
                await File.WriteAllBytesAsync(path, data);
                try
                {
                    await repository.LoadAsync(path);
                    throw new InvalidOperationException($"Corrupt package {index} was accepted.");
                }
                catch (InvalidDataException)
                {
                    // Expected: malformed packages must fail without changing application state.
                }
            }
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckRevisionCompaction()
    {
        var root = CreateTemporaryDirectory("merd-compaction");
        var path = Path.Combine(root, "compacted.merd");
        try
        {
            var project = MerdProject.CreateNew("Compaction");
            project = project with
            {
                Document = project.Document with
                {
                    Settings = project.Document.Settings with { CreateBackupOnSave = false }
                }
            };
            var repository = new MerdPackageRepository(
                storageOptions: new ZipRevisionStorageOptions(
                    MaximumObsoleteRevisions: 1,
                    MaximumUnusedRatio: 1,
                    MinimumUnusedBytes: long.MaxValue));
            repository.SaveAsync(path, project).GetAwaiter().GetResult();
            repository.SaveAsync(path, project).GetAwaiter().GetResult();
            repository.SaveAsync(path, project).GetAwaiter().GetResult();

            var index = new MerdZipRevisionStore().TryOpenLatestAsync(path).GetAwaiter().GetResult();
            Assert(index is { Segments.Count: 1 },
                "ZIP compaction did not remove obsolete physical revisions.");
            var reopened = repository.LoadAsync(path).GetAwaiter().GetResult();
            Assert(reopened.Document.Id == project.Document.Id
                   && reopened.Document.Title == project.Document.Title,
                "ZIP compaction changed the logical document.");
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task CheckFuzzedPackages()
    {
        var root = CreateTemporaryDirectory("merd-fuzzed-packages");
        try
        {
            var random = new Random(20260811);
            var repository = new MerdPackageRepository();
            for (var index = 0; index < 64; index++)
            {
                var path = Path.Combine(root, $"fuzz-{index:D2}.merd");
                using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    var manifest = archive.CreateEntry("manifest.json");
                    await using var stream = manifest.Open();
                    var bytes = new byte[random.Next(0, 4096)];
                    random.NextBytes(bytes);
                    await stream.WriteAsync(bytes);
                }

                try
                {
                    await repository.LoadAsync(path);
                    throw new InvalidOperationException($"Fuzzed package {index} was accepted.");
                }
                catch (Exception exception) when (exception is InvalidDataException or JsonException)
                {
                    // Expected validation boundary. Resource exhaustion and unexpected
                    // runtime exceptions are deliberately not swallowed by this test.
                }
            }
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckDomainNumericValidation()
    {
        var project = MerdProject.CreateNew("Numeric validation");
        var page = project.Document.FindFirstPage()!;
        page = page with { Page = page.Page! with { Settings = page.Page.Settings with { WidthMm = double.NaN } } };
        project = project with
        {
            Document = project.Document with
            {
                Nodes = [page],
                Settings = project.Document.Settings with { DefaultFontSizePt = double.PositiveInfinity }
            }
        };
        Assert(DomainRules.Validate(project).Count >= 2,
            "Non-finite document measurements passed domain validation.");
    }

    static void CheckDocumentCommandBoundary()
    {
        var session = new DocumentSession();
        var version = session.ChangeVersion;
        var result = session.Execute(new AddPageCommand());
        Assert(result.Succeeded && result.Value is not null,
            "A valid document command did not execute.");
        Assert(session.IsDirty && session.ChangeVersion > version,
            "A document command did not update session state.");
        Assert(session.Index.TryGetNode(result.Value!.Id, out var indexed)
               && ReferenceEquals(indexed, result.Value),
            "The document index did not contain the command-created node.");
    }

    static void CheckFailedDocumentCommandRollback()
    {
        var session = new DocumentSession();
        var title = session.Snapshot.Title;
        var revision = session.ChangeVersion;
        var result = session.Execute(new MutateThenFailCommand());

        Assert(!result.Succeeded, "A failing document command reported success.");
        Assert(session.Snapshot.Title == title
            && session.ChangeVersion == revision
            && !session.IsDirty,
            "A failing document command leaked a partial mutation into the active session.");
    }

    static void CheckDocumentRevisionConflict()
    {
        var session = new DocumentSession();
        var staleRevision = session.ChangeVersion;
        Assert(session.Execute(new AddPageCommand()).Succeeded,
            "The setup command for the revision conflict test failed.");
        var snapshot = session.Snapshot;
        var result = session.Execute(new AddPageCommand(), staleRevision);

        Assert(!result.Succeeded
               && session.ChangeVersion == snapshot.Revision
               && session.Index.Revision == snapshot.Revision,
            "A stale command changed the document or its revisioned index.");
    }

    static void CheckRevisionAwareDocumentIndex()
    {
        var first = DocumentNode.PageNode("First");
        var second = DocumentNode.PageNode("Second");
        var project = MerdProject.CreateNew("Indexed") with
        {
            Document = MerdProject.CreateNew("Indexed").Document with { Nodes = [first, second] }
        };
        var session = new DocumentSession();
        session.LoadDocument(project, null, false);
        session.Index.TryGetNode(second.Id, out var indexedSecondBefore);
        var revision = session.ChangeVersion;

        var updatedPage = first.Page! with { Blocks = [ParagraphBlock.FromText("Changed")] };
        var result = session.Execute(new ReplacePageContentCommand(first.Page.Id, updatedPage), revision);
        session.Index.TryGetNode(second.Id, out var indexedSecondAfter);

        Assert(result.Succeeded
               && session.Index.Revision == session.ChangeVersion
               && ReferenceEquals(indexedSecondBefore, indexedSecondAfter),
            "A page-local edit rebuilt an unaffected index branch or lost revision alignment.");
    }

    static void CheckDocumentSnapshotBoundary()
    {
        var session = new DocumentSession();
        var snapshot = session.Snapshot;
        var originalTitle = snapshot.Title;
        var secondRead = session.Snapshot;

        Assert(session.Snapshot.Title == originalTitle,
            "Reading an immutable snapshot changed the live aggregate.");
        Assert(ReferenceEquals(snapshot, secondRead) && ReferenceEquals(snapshot.Document, secondRead.Document),
            "An unchanged immutable snapshot was needlessly recreated or deep-cloned.");
        Assert(typeof(DocumentSnapshot).GetProperty("Project") is null,
            "DocumentSnapshot exposes the complete MerdProject aggregate.");
        Assert(!typeof(DocumentSession).GetMethods().Any(method => method.IsPublic
            && (method.ReturnType == typeof(MerdProject)
                || method.GetParameters().Any(parameter => parameter.ParameterType == typeof(MerdProject))
                    && !string.Equals(method.Name, nameof(DocumentSession.LoadDocument), StringComparison.Ordinal))),
            "DocumentSession publicly exposes the live MerdProject outside the explicit load boundary.");
        Assert(snapshot.Assets.Count == 0, "A document snapshot exposed mutable asset state.");
    }

    static void CheckDrawingLimits()
    {
        var project = MerdProject.CreateNew("Drawing limits");
        var strokes = new JsonArray(Enumerable.Range(0, DomainRules.MaxDrawingStrokes + 1)
            .Select(_ => (JsonNode)new JsonObject
            {
                ["colorHex"] = "#FF111111",
                ["thicknessMm"] = 0.7,
                ["points"] = new JsonArray(new JsonObject { ["x"] = 0, ["y"] = 0 })
            }).ToArray());
        var drawing = new PluginBlock
        {
            PluginId = "antoniodim.merd.media",
            TypeId = "canvas",
            Data = Payload(new JsonObject { ["strokes"] = strokes })
        };
        project = WithFirstPageBlocks(project, drawing);
        Assert(drawing.Data["strokes"]!.AsArray().Count > DomainRules.MaxDrawingStrokes,
            "The drawing limit fixture is not oversized.");
    }

    static void CheckPluginIdentifierPolicy()
    {
        Assert(MerdIdentifiers.IsValid("com.example.plugin"),
            "A normal plug-in identifier was rejected.");
        Assert(!MerdIdentifiers.IsValid("invalid:plugin"),
            "The identifier policy accepted a Windows-incompatible plug-in ID.");
        AssertThrows<InvalidDataException>(
            () => new MerdPluginMetadata("invalid:plugin", "Invalid", "Tests", new Version(1, 0)).Validate(),
            "Invalid plug-in metadata was accepted.");
    }

    static void CheckPluginQuarantineRoundTrip()
    {
        var document = MerdDocument.CreateNew("Quarantine") with
        {
            PluginQuarantine = [new PluginQuarantineEntry
            {
            Kind = "document-state",
            PluginId = "com.example.plugin",
            TypeId = "state",
            SchemaVersion = 2,
            Reason = "invalid state",
            Data = Payload(new JsonObject { ["preserve"] = true })
            }]
        };
        var restored = DocumentSnapshot.Create(new MerdProject { Document = document }).Document;
        Assert(restored.PluginQuarantine.Length == 1
               && restored.PluginQuarantine[0].Data["preserve"]?.GetValue<bool>() == true,
            "Quarantined plug-in data was not preserved by persistence.");
    }

    static void CheckImportValidation()
    {
        var session = new DocumentSession();
        var original = session.Snapshot;
        var coordinator = new ImportExportCoordinator([new InvalidDocumentImporter()], [], session);
        var result = coordinator.ImportAsync("invalid.fixture").GetAwaiter().GetResult();
        Assert(!result.Succeeded
            && session.ChangeVersion == original.Revision
            && session.Snapshot.DocumentId == original.DocumentId,
            "An invalid imported aggregate replaced the active document session.");
    }

    static void CheckAssetPreparation()
    {
        var session = new DocumentSession();
        var service = new AssetService(
            session,
            new FixedAssetFileReader(new AssetFileContent("sample.pdf", "application/pdf", [1, 2, 3])));
        var prepared = service.PrepareFileAsync("sample.pdf").GetAwaiter().GetResult();
        Assert(session.Snapshot.Assets.Count == 0 && !session.IsDirty,
            "Preparing an asset changed the active document before the caller committed it.");

        service.CommitPrepared(prepared);
        Assert(session.Snapshot.Assets.ContainsKey(prepared.Id) && session.IsDirty,
            "Committing a prepared asset did not update the document session.");

        var tampered = ProjectAsset.Create(prepared.Id, "tampered.pdf", "application/pdf", [9]);
        AssertThrows<InvalidDataException>(
            () => service.CommitPrepared(tampered),
            "Asset commit accepted different content under an existing identifier.");
    }

    static void CheckPageScopedAssets()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var first = WithBlocks(DocumentNode.PageNode("First"), PluginImage(firstId));
        var second = WithBlocks(DocumentNode.PageNode("Second"), PluginImage(secondId));
        var scoped = DocumentAssetReferences.Collect(first.Page!);
        Assert(scoped.SetEquals([firstId]) && !scoped.Contains(secondId),
            "A page asset inventory included assets belonging only to another page.");

        var project = MerdProject.CreateNew("Assets") with
        {
            Document = MerdProject.CreateNew("Assets").Document with { Nodes = [first, second] },
            Assets = System.Collections.Immutable.ImmutableDictionary<Guid, ProjectAsset>.Empty
                .Add(firstId, ProjectAsset.Create(firstId, "first.png", "image/png", [1]))
                .Add(secondId, ProjectAsset.Create(secondId, "second.png", "image/png", [2]))
        };
        var session = new DocumentSession();
        session.LoadDocument(project, null, false);
        Assert(new DocumentStructureService(session).Delete(first)
               && !session.Snapshot.Assets.ContainsKey(firstId)
               && session.Snapshot.Assets.ContainsKey(secondId)
               && project.Assets.ContainsKey(firstId),
            "Deleting a page retained its orphaned asset in the live session.");
    }

    static void CheckDocumentRecoveryLifecycle()
    {
        var root = CreateTemporaryDirectory("merd-recovery");
        try
        {
            var paths = new TestAppPaths(root);
            var recovery = new DocumentRecoveryService(new MerdPackageRepository(), paths);
            var project = MerdProject.CreateNew("Recoverable");
            recovery.SaveAsync(project).GetAwaiter().GetResult();
            recovery.SaveAsync(project).GetAwaiter().GetResult();
            var snapshot = recovery.GetLatestAsync().GetAwaiter().GetResult();
            Assert(snapshot?.Project.Document.Title == "Recoverable"
                && Directory.EnumerateFiles(paths.RecoveryDirectory, "*.bak").Any() == false,
                "Recovery did not round-trip or created normal-save backups.");
            recovery.DeleteAsync(project.Document.Id).GetAwaiter().GetResult();
            Assert(!Directory.EnumerateFiles(paths.RecoveryDirectory).Any(),
                "Recovery files were not removed after completion.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckFailedSavePreservesSession()
    {
        var session = new DocumentSession();
        var assetId = Guid.NewGuid();
        var originalModifiedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var project = MerdProject.CreateNew("Original");
        project = project with
        {
            Document = project.Document with { ModifiedUtc = originalModifiedUtc },
            Assets = project.Assets.Add(assetId, ProjectAsset.Create(
                assetId, "unused.bin", "application/octet-stream", [1, 2, 3]))
        };
        session.LoadDocument(project, path: null, isDirty: true);

        var service = new DocumentService(
            session,
            new MutatingFailingRepository(),
            new FixedClock(originalModifiedUtc.AddDays(1)));
        var result = service.SaveAsync("failed.merd").GetAwaiter().GetResult();

        Assert(!result.Succeeded
            && session.IsDirty
            && session.CurrentPath is null
            && session.Snapshot.Title == "Original"
            && session.Snapshot.ModifiedUtc == originalModifiedUtc
            && session.Snapshot.Assets.ContainsKey(assetId),
            "A failed save changed the active document session.");
    }

    static void CheckConcurrentEditDuringSave()
    {
        var session = new DocumentSession();
        session.LoadDocument(MerdProject.CreateNew("Concurrent"), path: null, isDirty: true);
        var repository = new CallbackRepository(() => session.Execute(new AddPageCommand()));
        var service = new DocumentService(session, repository, new FixedClock(DateTimeOffset.UtcNow));

        var result = service.SaveAsync("concurrent.merd").GetAwaiter().GetResult();
        Assert(result.Succeeded && session.IsDirty && session.CurrentPath == "concurrent.merd",
            "An edit made during persistence was incorrectly marked as saved.");
    }

    static void CheckLatestNavigationWins()
    {
        var project = MerdProject.CreateNew("Navigation");
        var first = project.Document.FindFirstPage()!;
        var second = DocumentNode.PageNode("Second");
        project = project with { Document = project.Document with { Nodes = project.Document.Nodes.Add(second) } };
        var session = new DocumentSession();
        session.LoadDocument(project, path: null, isDirty: false);
        var editor = new RecordingEditorGateway();
        var state = new BlockingStateCoordinator();
        using var navigator = new WorkspaceNavigator(session, editor, state);

        var firstNavigation = navigator.NavigateAsync(first.Id);
        state.FirstFlushStarted.Task.GetAwaiter().GetResult();
        var secondNavigation = navigator.NavigateAsync(second.Id);
        state.ReleaseFirstFlush();
        Task.WhenAll(firstNavigation, secondNavigation).GetAwaiter().GetResult();

        Assert(navigator.SelectedNodeId == second.Id && editor.LastPageId == second.Page!.Id,
            "A newer navigation request was dropped while an earlier page was flushing.");
    }

    static void CheckCancellationPropagation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var session = new DocumentSession();
        var documentService = new DocumentService(
            session,
            new MutatingFailingRepository(),
            new FixedClock(DateTimeOffset.UtcNow));
        AssertThrows<OperationCanceledException>(
            () => documentService.OpenAsync("cancelled.merd", cancellation.Token).GetAwaiter().GetResult(),
            "Opening a document converted cancellation into an ordinary failure.");

        var coordinator = new ImportExportCoordinator(
            [new InvalidDocumentImporter()],
            [new MutatingExporter()],
            session);
        AssertThrows<OperationCanceledException>(
            () => coordinator.ImportAsync("cancelled.fixture", cancellation.Token).GetAwaiter().GetResult(),
            "Import converted cancellation into an ordinary failure.");
        AssertThrows<OperationCanceledException>(
            () => coordinator.ExportAsync("cancelled.mutating", cancellation.Token).GetAwaiter().GetResult(),
            "Export converted cancellation into an ordinary failure.");
    }

    static void CheckExportSnapshotIsolation()
    {
        var root = CreateTemporaryDirectory("merd-export-snapshot");
        try
        {
            var session = new DocumentSession();
            var assetId = Guid.NewGuid();
            var project = MerdProject.CreateNew("Original");
            project = project with
            {
                Assets = project.Assets.Add(assetId, ProjectAsset.Create(
                    assetId, "original.bin", "application/octet-stream", [1, 2, 3]))
            };
            session.LoadDocument(project, path: null, isDirty: true);
            var coordinator = new ImportExportCoordinator([], [new MutatingExporter()], session);
            var result = coordinator.ExportAsync(Path.Combine(root, "document.mutating")).GetAwaiter().GetResult();
            Assert(result.Succeeded
                && session.Snapshot.Title == "Original"
                && ReadAssetBytes(session.Snapshot.Assets[assetId]).AsSpan().SequenceEqual(new byte[] { 1, 2, 3 }),
                "An exporter changed the active document session.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckEditorLoadPayloadExcludesAssets()
    {
        var registry = new MerdPluginRegistry();
        Register(registry, "test.transfer", new EditorNodeProvider("transfer", "transferNode"));
        var mapper = new TiptapDocumentMapper(registry);
        var assetId = Guid.NewGuid();
        var project = MerdProject.CreateNew("Transfer");
        project = project with
        {
            Assets = project.Assets.Add(assetId, ProjectAsset.Create(
                assetId, "large.bin", "application/octet-stream", new byte[4 * 1024 * 1024]))
        };
        project = WithFirstPageBlocks(project,
        [
            new PluginBlock
        {
            PluginId = "test.transfer",
            TypeId = "transfer",
            SchemaVersion = 1,
            Data = PluginPayload.EmptyObject,
            AssetIds = [assetId]
        }
        ]);
        var page = project.Document.FindFirstPage()!.Page!;

        var payload = mapper.CreateLoadPayload(page);
        Assert(!payload.ContainsKey("assets") && payload.ToJsonString().Length < 100_000,
            "The editor load payload embedded project asset bytes instead of using the chunked bridge.");
    }

    static void CheckEditorMappingRejectsLossyContent()
    {
        var mapper = new TiptapDocumentMapper(new MerdPluginRegistry());
        var page = new PageContent { Blocks = [ParagraphBlock.FromText("Keep")] };

        AssertThrows<InvalidDataException>(
            () => mapper.ApplyTiptapDocument(EditorDocument(new JsonObject { ["type"] = "unknownBlock" }), page),
            "An unknown editor block was silently discarded.");
        Assert(page.Blocks.Single() is ParagraphBlock preserved && preserved.PlainText == "Keep",
            "A rejected editor document changed the target page.");

        AssertThrows<InvalidDataException>(
            () => mapper.ApplyTiptapDocument(EditorDocument(new JsonObject
            {
                ["type"] = "paragraph",
                ["attrs"] = new JsonObject { ["blockId"] = "invalid" }
            }), page),
            "An invalid editor block identifier was replaced silently.");

        AssertThrows<InvalidDataException>(
            () => mapper.ApplyTiptapDocument(EditorDocument(new JsonObject
            {
                ["type"] = "paragraph",
                ["attrs"] = new JsonObject { ["blockId"] = Guid.NewGuid().ToString("D") },
                ["content"] = new JsonArray(new JsonObject { ["type"] = "unknownInline" })
            }), page),
            "An unknown inline node was silently discarded.");

        AssertThrows<InvalidDataException>(
            () => mapper.ApplyTiptapDocument(EditorDocument(new JsonObject
            {
                ["type"] = "paragraph",
                ["attrs"] = new JsonObject { ["blockId"] = Guid.NewGuid().ToString("D") },
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = "Marked",
                    ["marks"] = new JsonArray(new JsonObject { ["type"] = "unknownMark" })
                })
            }), page),
            "An unknown text mark was silently discarded.");
    }

    static void CheckEditorListsRejectBlockContent()
    {
        var mapper = new TiptapDocumentMapper(new MerdPluginRegistry());
        var page = new PageContent { Blocks = [ParagraphBlock.FromText("Keep")] };
        var listItem = new JsonObject
        {
            ["type"] = "listItem",
            ["content"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "paragraph",
                    ["attrs"] = new JsonObject { ["blockId"] = Guid.NewGuid().ToString("D") }
                },
                new JsonObject
                {
                    ["type"] = "mathBlock",
                    ["attrs"] = new JsonObject
                    {
                        ["blockId"] = Guid.NewGuid().ToString("D"),
                        ["latex"] = "x^2"
                    }
                })
        };
        var document = EditorDocument(new JsonObject
        {
            ["type"] = "bulletList",
            ["attrs"] = new JsonObject { ["blockId"] = Guid.NewGuid().ToString("D") },
            ["content"] = new JsonArray(listItem)
        });

        AssertThrows<InvalidDataException>(
            () => mapper.ApplyTiptapDocument(document, page),
            "A block plug-in was accepted inside a list item that cannot represent it.");
        Assert(page.Blocks.Single() is ParagraphBlock preserved && preserved.PlainText == "Keep",
            "Rejecting block plug-in content changed the last valid page state.");

        var root = FindRepositoryRoot();
        var editor = File.ReadAllText(Path.Combine(root, "src", "MERD.Editor.Tiptap", "src", "editor.ts"));
        Assert(editor.Contains("listItem: false", StringComparison.Ordinal)
            && editor.Contains("content: 'paragraph'", StringComparison.Ordinal),
            "The editor still allows block content inside MERD list items.");

        var gateway = string.Join(Environment.NewLine, Directory.EnumerateFiles(
                Path.Combine(root, "src", "MERD.Avalonia", "Editor"),
                "NativeWebEditor*.cs")
            .Select(File.ReadAllText));
        var operations = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Editor", "EditorOperationRegistry.cs"));
        Assert(gateway.Contains("FailSnapshot(payload, exception)", StringComparison.Ordinal)
            && gateway.Contains("_operations.FailSnapshot", StringComparison.Ordinal)
            && operations.Contains("completion.TrySetException(exception)", StringComparison.Ordinal),
            "A rejected editor snapshot can still leave FlushAsync waiting for a timeout.");
    }

    static JsonObject EditorDocument(JsonObject block)
        => new()
        {
            ["type"] = "doc",
            ["content"] = new JsonArray(block)
        };

    static void CheckEditorListIdentifiers()
    {
        var itemId = Guid.NewGuid();
        var source = new ListBlock
        {
            Items = [new ListItemContent { Id = itemId, Runs = [new InlineRun { Text = "Item" }] }]
        };
        var mapper = new TiptapDocumentMapper(new MerdPluginRegistry());
        var target = mapper.ApplyTiptapDocument(EditorDocument(mapper.ToNode(source)), new PageContent());
        Assert(target.Blocks.Single() is ListBlock restored
               && restored.Items.Single().Id == itemId,
            "A list item identifier changed during the editor round-trip.");
    }

    static void CheckEditorInlineIdentifiers()
    {
        var mapper = new TiptapDocumentMapper(new MerdPluginRegistry());
        var run = new InlineRun { Text = "Stable inline content" };
        var paragraph = ParagraphBlock.FromText(string.Empty) with { Runs = [run] };
        var page = new PageContent { Blocks = [paragraph] };
        var id = run.Id;

        page = mapper.ApplyTiptapDocument(EditorDocument(mapper.ToNode(paragraph)), page);

        Assert(page.Blocks.Single() is ParagraphBlock restored
               && restored.Runs.Single().Id == id,
            "An inline content identifier changed during the editor round-trip.");
    }

    static void CheckDictionaryDefinitionEditorRoundTrip()
    {
        var registry = new MerdPluginRegistry();
        Register(registry, "antoniodim.merd.dictionary", new DictionaryDefinitionProvider());
        var mapper = new TiptapDocumentMapper(registry);
        var blockId = Guid.NewGuid();
        var source = new PluginBlock
        {
            Id = blockId,
            PluginId = "antoniodim.merd.dictionary",
            TypeId = "definition",
            SchemaVersion = 1,
            Data = Payload(new JsonObject
            {
                ["term"] = "Code term",
                ["blocks"] = new JsonArray(
                    new JsonObject
                    {
                        ["type"] = "paragraph",
                        ["id"] = Guid.NewGuid().ToString("D"),
                        ["runs"] = new JsonArray(
                            new JsonObject
                            {
                                ["id"] = Guid.NewGuid().ToString("D"),
                                ["text"] = "definition",
                                ["style"] = new JsonObject { ["code"] = true }
                            })
                    })
            })
        };

        var page = new PageContent { Blocks = [source] };
        var editorNode = mapper.ToNode(source);
        var restored = mapper.ApplyTiptapDocument(EditorDocument(editorNode), page).Blocks.Single();

        Assert(restored is PluginBlock definition
               && definition.Id == blockId
               && definition.Data["term"]?.GetValue<string>() == "Code term"
               && definition.Data["blocks"] is JsonArray blocks
               && blocks.Count == 1
               && blocks[0]?["runs"]?[0]?["text"]?.GetValue<string>() == "definition"
               && blocks[0]?["runs"]?[0]?["style"]?["code"]?.GetValue<bool>() == true,
            "A Dictionary definition could not survive the editor round-trip.");
    }

    static void CheckEditorCommandSchema()
    {
        var payload = new EditorCommandPayload("format.toggle-bold").ToJson();
        Assert(payload["command"]?.GetValue<string>() == "format.toggle-bold",
            "A valid editor command was not serialized.");
        AssertThrows<InvalidDataException>(
            () => new EditorCommandPayload("invalid command\n").ToJson(),
            "An invalid editor command identifier was accepted.");
    }

    static void CheckEditorIncrementalUpdateSchema()
    {
        var pageId = Guid.NewGuid();
        var blockId = Guid.NewGuid();
        var payload = new EditorIncrementalUpdatePayload(
            pageId,
            4,
            blockId,
            new JsonObject { ["type"] = "paragraph" });
        var json = payload.ToJson();
        Assert(json["pageId"]?.GetValue<string>() == pageId.ToString("D")
               && json["blockId"]?.GetValue<string>() == blockId.ToString("D"),
            "An incremental editor update lost its stable identifiers.");
        AssertThrows<InvalidDataException>(
            () => new EditorIncrementalUpdatePayload(pageId, 4, blockId, null).ToJson(),
            "An incremental editor update without a block was accepted.");
    }

    static void CheckEditorQueuePolicy()
    {
        var queue = new EditorPendingMessageQueue(2);
        queue.Enqueue(new EditorEnvelope(EditorMessageTypes.InsertContent), 1);
        queue.Enqueue(new EditorEnvelope(EditorMessageTypes.Focus), 1);
        AssertThrows<InvalidOperationException>(
            () => queue.Enqueue(new EditorEnvelope(EditorMessageTypes.RequestSnapshot), 1),
            "A full editor queue discarded an earlier operation instead of applying backpressure.");
        Assert(queue.TryDequeue(out var first) && first.Envelope.Type == EditorMessageTypes.InsertContent,
            "Editor queue backpressure changed the order of retained operations.");

        queue.Clear();
        queue.Enqueue(new EditorEnvelope(EditorMessageTypes.InsertContent), 2);
        queue.Enqueue(new EditorEnvelope(EditorMessageTypes.SetTheme, new JsonObject { ["value"] = 1 }), 2);
        queue.Enqueue(new EditorEnvelope(EditorMessageTypes.SetTheme, new JsonObject { ["value"] = 2 }), 2);
        var rejected = queue.PrepareForRecovery(3);
        Assert(rejected == 1
               && queue.TryDequeue(out var replayed)
               && replayed.Envelope.Type == EditorMessageTypes.SetTheme
               && replayed.Generation == 3
               && !queue.TryDequeue(out _),
            "Editor recovery did not retain only the latest replayable state.");
    }

    static void CheckEditorSnapshotTransfers()
    {
        var transfers = new EditorSnapshotTransferBuffer(2, 4);
        transfers.Begin(new JsonObject { ["transferId"] = "first" });
        transfers.Append(new JsonObject { ["transferId"] = "first", ["chunk"] = "123" });
        AssertThrows<InvalidDataException>(
            () => transfers.Begin(new JsonObject { ["transferId"] = "first" }),
            "A duplicate editor snapshot transfer replaced pending data.");
        transfers.Begin(new JsonObject { ["transferId"] = "second" });
        transfers.Append(new JsonObject { ["transferId"] = "second", ["chunk"] = "4" });
        AssertThrows<InvalidDataException>(
            () => transfers.Append(new JsonObject { ["transferId"] = "first", ["chunk"] = "5" }),
            "The aggregate editor snapshot transfer budget was not enforced.");
        AssertThrows<InvalidDataException>(
            () => transfers.Commit(new JsonObject { ["transferId"] = "first" }),
            "An overflowed editor snapshot transfer remained committable.");
        Assert(transfers.Commit(new JsonObject { ["transferId"] = "second" }).GetValue<int>() == 4,
            "Rejecting one editor snapshot transfer corrupted another transfer.");
    }

    static void CheckSnapshotAssetSharing()
    {
        var sourceBytes = new byte[8 * 1024 * 1024];
        sourceBytes[0] = 1;
        var asset = ProjectAsset.Create("asset.bin", "application/octet-stream", sourceBytes);
        var project = MerdProject.CreateNew("Snapshot");
        project = project with { Assets = project.Assets.Add(asset.Id, asset) };

        _ = DocumentSnapshot.Create(project);
        var allocationStart = GC.GetAllocatedBytesForCurrentThread();
        var snapshot = DocumentSnapshot.Create(project);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
        Assert(ReferenceEquals(asset, snapshot.Assets[asset.Id]),
            "A snapshot copied immutable asset data instead of sharing it.");
        Assert(ReferenceEquals(project.Document, snapshot.Document),
            "An immutable snapshot copied the document instead of sharing it.");
        Assert(allocated < sourceBytes.Length / 4,
            $"Snapshot creation allocated {allocated} bytes for an immutable {sourceBytes.Length}-byte asset.");
        sourceBytes[0] = 9;
        Assert(asset.Content.TryGetMemory()!.Value.Span[0] == 1, "ProjectAsset retained a mutable caller-owned buffer.");
    }

    static async Task CheckAssetStreamingContent()
    {
        IAssetContent asset = ProjectAsset.Create("stream.bin", "application/octet-stream", [1, 2, 3]).Content;
        await using var stream = await asset.OpenReadAsync();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        Assert(copy.ToArray().AsSpan().SequenceEqual(new byte[] { 1, 2, 3 })
               && asset.Length == 3
               && asset.TryGetMemory()?.Length == 3,
            "Asset content did not expose a consistent streaming and memory view.");
    }

    static void CheckExplicitPluginAssetReferences()
    {
        var incidentalId = Guid.NewGuid();
        var explicitId = Guid.NewGuid();
        var project = MerdProject.CreateNew("References");
        project = project with
        {
            Document = project.Document with
            {
                PluginStates = [new PluginDocumentState
                {
                    PluginId = "test.state",
                    SchemaVersion = 1,
                        Data = Payload(new JsonObject { ["ordinaryText"] = incidentalId.ToString("D") }),
                    AssetIds = [explicitId]
                }]
            }
        };

        var references = DocumentAssetReferences.Collect(project.Document);
        Assert(!references.Contains(incidentalId) && references.Contains(explicitId),
            "Plug-in state asset discovery used incidental JSON strings instead of its explicit inventory.");
    }

    static void CheckDiagnosticLogging()
    {
        var root = CreateTemporaryDirectory("merd-log");
        try
        {
            var paths = new TestAppPaths(root);
            var timestamp = new DateTimeOffset(2026, 8, 4, 12, 0, 0, TimeSpan.Zero);
            var log = new FileDiagnosticLog(paths, "test", new FixedClock(timestamp));
            log.Write(new IOException($"Could not read {root}."), $"open {root}");

            var path = Directory.EnumerateFiles(log.LogsDirectory, "*.jsonl").Single();
            var content = File.ReadAllText(path);
            using var json = JsonDocument.Parse(content);
            Assert(json.RootElement.GetProperty("timestampUtc").GetDateTimeOffset() == timestamp
                   && json.RootElement.TryGetProperty("eventId", out _),
                "The diagnostic entry is not structured or did not use the injected clock.");
            Assert(!content.Contains(root, StringComparison.OrdinalIgnoreCase)
                   && content.Contains("<temporary>", StringComparison.Ordinal),
                "The diagnostic log exposed a local temporary path.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckMarkdownInterchange()
    {
        var root = CreateTemporaryDirectory("merd-markdown");
        try
        {
            var input = Path.Combine(root, "input.md");
            File.WriteAllText(input, "# Chapter\n\n## Page\n\nText with **bold** and [link](https://example.test).\n\n- one\n- two\n");
            var importer = new MarkdownImporter();
            var project = importer.ImportAsync(input).GetAwaiter().GetResult();
            var page = project.Document.FindFirstPage()?.Page;
            Assert(page is not null
                   && page.Blocks.OfType<ParagraphBlock>().Any(block => block.Runs.Any(run => run.Style.Bold))
                   && page.Blocks.OfType<ListBlock>().Single().Items.Length == 2,
                "The CommonMark importer did not preserve basic inline and list structure.");

            project = project with
            {
                Document = project.Document with
                {
                    PluginStates = project.Document.PluginStates.Add(new PluginDocumentState
                    {
                        PluginId = "test.state",
                        SchemaVersion = 1,
                        Data = Payload(new JsonObject())
                    })
                }
            };
            var warnings = new MarkdownExporter().Analyze(DocumentSnapshot.Create(project));
            Assert(warnings.Any(item => item.Code == "page-layout")
                   && warnings.Any(item => item.Code == "plugin-state"),
                "The Markdown exporter did not disclose known lossy conversions.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckAtomicSidecarExport()
    {
        var root = CreateTemporaryDirectory("merd-export");
        try
        {
            var assetId = Guid.NewGuid();
            var project = MerdProject.CreateNew("Export");
            project = project with
            {
                Assets = project.Assets.Add(assetId, ProjectAsset.Create(
                    assetId, "image.png", "image/png", [1, 2, 3]))
            };
            project = WithFirstPageBlocks(project, PluginImage(assetId));
            var target = Path.Combine(root, "export.md");
            DocumentExporterSafety.ExportAtomicallyAsync(new MarkdownExporter(), project, target).GetAwaiter().GetResult();
            var markdown = File.ReadAllText(target);
            var referencedDirectory = Directory.EnumerateDirectories(root, "export_assets.*").Single();
            Assert(markdown.Contains(Path.GetFileName(referencedDirectory) + "/", StringComparison.Ordinal)
                && Directory.EnumerateFiles(referencedDirectory).Count() == 1
                && !markdown.Contains(".tmp_assets", StringComparison.Ordinal),
                "Atomic Markdown export did not commit its sidecar asset directory consistently.");

            DocumentExporterSafety.ExportAtomicallyAsync(new MarkdownExporter(), project, target).GetAwaiter().GetResult();
            var currentDirectory = Directory.EnumerateDirectories(root, "export_assets.*").Single();
            Assert(!string.Equals(referencedDirectory, currentDirectory, StringComparison.OrdinalIgnoreCase)
                   && !Directory.Exists(referencedDirectory),
                "A committed Markdown export retained an obsolete sidecar version.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckPortablePdfExport()
    {
        var root = CreateTemporaryDirectory("merd-pdf");
        try
        {
            var path = Path.Combine(root, "portable.pdf");
            var project = WithFirstPageBlocks(
                MerdProject.CreateNew("Portable PDF"),
                ParagraphBlock.FromText("Portable text"));
            new PdfExporter().ExportAsync(project, path).GetAwaiter().GetResult();

            var bytes = File.ReadAllBytes(path);
            Assert(bytes.Length > 1024
                   && bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8),
                "PDF export did not produce a valid PDF document.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckDictionaryEditorMessageContract()
    {
        var blockId = Guid.NewGuid();
        var pageContentId = Guid.NewGuid();
        var payload = DictionaryEditorProtocol.Encode(
            new DictionaryFocusDefinition(blockId, pageContentId));
        Assert(DictionaryEditorProtocol.TryDecode<DictionaryFocusDefinition>(payload, out var decoded)
               && decoded == new DictionaryFocusDefinition(blockId, pageContentId),
            "Dictionary focus messages do not preserve block and page-content identities.");

        var root = FindRepositoryRoot();
        var editor = File.ReadAllText(Path.Combine(root, "src", "MERD.Editor.Tiptap", "src", "editor.ts"));
        var envelope = File.ReadAllText(Path.Combine(root, "src", "MERD.Editor.Tiptap", "src", "plugin-envelope.ts"));
        var dictionary = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Plugins", "MERD.Plugin.Dictionary", "bundle", "editor", "dictionary.js"));
        Assert(editor.Contains("createPluginEnvelope(", StringComparison.Ordinal)
               && envelope.Contains("contractVersion: 1", StringComparison.Ordinal)
               && envelope.Contains("generation: context.generation", StringComparison.Ordinal)
               && dictionary.Contains("sdk.send('entryActivated'", StringComparison.Ordinal),
            "Dictionary activation is not carried by the versioned, page-scoped editor envelope.");
    }

    static void CheckCanonicalDocumentSmokeTest()
    {
        var source = Environment.GetEnvironmentVariable("MERD_SMOKE_DOCUMENT");
        if (string.IsNullOrWhiteSpace(source)) return;
        if (!File.Exists(source)) throw new FileNotFoundException("Smoke-test document was not found.", source);

        var root = CreateTemporaryDirectory("canonical-document-smoke");
        var copy = Path.Combine(root, "smoke.merd");
        File.Copy(source, copy);
        try
        {
            var repository = new MerdPackageRepository();
            var opened = repository.LoadAsync(copy).GetAwaiter().GetResult();
            var before = CanonicalInventory(opened);
            Assert(before.Pages > 0 && before.DictionaryDefinitions > 0,
                "The canonical document opened without its pages or Dictionary definitions.");
            repository.SaveAsync(copy, opened).GetAwaiter().GetResult();
            var reopened = repository.LoadAsync(copy).GetAwaiter().GetResult();
            Assert(CanonicalInventory(reopened) == before,
                "A canonical document changed semantically after a save and reopen cycle.");
        }
        finally { Directory.Delete(root, true); }
    }

    static CanonicalDocumentInventory CanonicalInventory(MerdProject project)
    {
        var pages = project.Document.Traverse().Where(node => node.Page is not null).ToArray();
        var definitions = pages.SelectMany(node => node.Page!.Blocks)
            .OfType<PluginBlock>()
            .Count(block => block.PluginId == DictionaryPlugin.PluginId
                            && block.TypeId.Equals("definition", StringComparison.OrdinalIgnoreCase));
        return new CanonicalDocumentInventory(
            pages.Length,
            project.Document.Traverse().Count(),
            project.Assets.Count,
            definitions,
            project.Document.PluginQuarantine.Length);
    }

    readonly record struct CanonicalDocumentInventory(
        int Pages,
        int Nodes,
        int Assets,
        int DictionaryDefinitions,
        int QuarantinedContents);

    static void CheckStorageBoundaries()
    {
        var infrastructure = typeof(MerdPackageRepository).Assembly;
        Assert(infrastructure.GetExportedTypes().All(type =>
                   type.Name is not "IZipRevisionStore" and not "MerdZipRevisionStore" and not "ZipRevisionIndex")
               && infrastructure.GetType("MERD.Infrastructure.Storage.MerdAssetSource") is not null,
            "ZIP revision mechanics or asset sourcing leak through the repository API.");
    }

    static void CheckEditorGatewayResponsibilities()
    {
        var root = FindRepositoryRoot();
        var gateway = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Editor", "NativeWebEditorGateway.cs"));
        Assert(gateway.Contains("EditorPageSession _pageSession", StringComparison.Ordinal)
               && gateway.Contains("EditorUiTaskRunner _tasks", StringComparison.Ordinal)
               && !gateway.Contains("async void Forget", StringComparison.Ordinal),
            "The WebView facade still owns raw page state or abandons asynchronous operations.");
    }

    static void CheckPluginPanelLifetime()
    {
        var lifetime = new CountingDisposable();
        var panel = new MerdPluginPanelInstance(new object(), new object(), lifetime);
        panel.Dispose();
        panel.Dispose();
        Assert(lifetime.DisposeCount == 1, "A plug-in panel lifetime was disposed more than once.");

        var root = FindRepositoryRoot();
        var navigationView = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia.PluginAdapters",
            "PluginAdapters", "Navigation", "DocumentNavigatorView.axaml.cs"));
        var panelManager = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Docking", "ToolPanelManager.cs"));
        Assert(!navigationView.Contains("DetachedFromVisualTree", StringComparison.Ordinal)
               && panelManager.Contains("panel.Lifetime.Dispose()", StringComparison.Ordinal),
            "A visual detach still owns panel disposal instead of ToolPanelManager.");
    }

    static void CheckProjectBoundaries()
    {
        var root = FindRepositoryRoot();
        var sdkOnlyPlugins = new[]
        {
            "MERD.Plugin.Code", "MERD.Plugin.Math", "MERD.Plugin.Media", "MERD.Plugin.Formats",
            "MERD.Plugin.Dictionary", "MERD.Plugin.Navigation", "MERD.Plugin.Lectern"
        };
        foreach (var name in sdkOnlyPlugins)
        {
            var directory = Path.Combine(root, "src", "MERD.Plugins", name);
            var projectText = File.ReadAllText(Path.Combine(directory, name + ".csproj"));
            Assert(projectText.Contains("MERD.Plugin.SDK", StringComparison.Ordinal)
                   && !projectText.Contains("MERD.Domain", StringComparison.Ordinal)
                   && !projectText.Contains("MERD.Application", StringComparison.Ordinal)
                   && !projectText.Contains("MERD.Plugin.Contracts", StringComparison.Ordinal)
                   && !projectText.Contains("Avalonia", StringComparison.Ordinal),
                $"SDK-only plug-in still references a host layer: {name}");
            foreach (var source in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
                         .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                                        && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)))
            {
                var sourceText = File.ReadAllText(source);
                Assert(!sourceText.Contains("using MERD.Domain", StringComparison.Ordinal)
                       && !sourceText.Contains("using MERD.Application", StringComparison.Ordinal)
                       && !sourceText.Contains("using MERD.Extensibility", StringComparison.Ordinal)
                       && !sourceText.Contains("using Avalonia", StringComparison.Ordinal)
                       && !sourceText.Contains("IServiceProvider", StringComparison.Ordinal),
                    $"SDK-only plug-in source escaped its capability boundary: {source}");
            }
        }
        var pluginProjects = Directory.EnumerateFiles(Path.Combine(root, "src", "MERD.Plugins"), "*.csproj", SearchOption.AllDirectories);
        foreach (var project in pluginProjects)
        {
            var text = File.ReadAllText(project);
            Assert(!text.Contains("MERD.Avalonia", StringComparison.OrdinalIgnoreCase)
                   && !text.Contains("MERD.Presentation", StringComparison.OrdinalIgnoreCase),
                $"Native plug-in depends on a concrete host or presentation project: {project}");
        }
        var pluginSources = Directory.EnumerateFiles(Path.Combine(root, "src", "MERD.Plugins"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase));
        foreach (var source in pluginSources)
        {
            var text = File.ReadAllText(source);
            Assert(!text.Contains("MainWindowViewModel", StringComparison.Ordinal)
                   && !text.Contains("MERD.Presentation", StringComparison.Ordinal)
                   && !text.Contains("MERD.Avalonia", StringComparison.Ordinal)
                   && !text.Contains("avares://MERD/", StringComparison.Ordinal),
                $"Native plug-in depends on concrete host implementation details: {source}");
        }
        var manifests = Directory.EnumerateFiles(Path.Combine(root, "src", "MERD.Plugins"), "plugin.json", SearchOption.AllDirectories);
        foreach (var manifestPath in manifests)
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var version = manifest.RootElement.GetProperty("version").GetString();
            Assert(Version.TryParse(version, out var parsedVersion) && parsedVersion >= new Version(0, 1, 0),
                $"Plug-in does not declare a valid independent version: {manifestPath}");
        }
        var domainProject = File.ReadAllText(Path.Combine(root, "src", "MERD.Domain", "MERD.Domain.csproj"));
        Assert(!domainProject.Contains("Avalonia", StringComparison.OrdinalIgnoreCase)
            && !domainProject.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase),
            "Domain depends on UI or infrastructure.");
        var uiContractsProject = File.ReadAllText(Path.Combine(root, "src", "MERD.UI.Contracts", "MERD.UI.Contracts.csproj"));
        Assert(!uiContractsProject.Contains("MERD.Extensibility", StringComparison.OrdinalIgnoreCase),
            "UI.Contracts depends on the plug-in runtime instead of host-neutral UI descriptions.");
        var desktopProject = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "MERD.Avalonia.csproj"));
        var pluginAdaptersProject = Path.Combine(root, "src", "MERD.Avalonia.PluginAdapters", "MERD.Avalonia.PluginAdapters.csproj");
        Assert(File.Exists(pluginAdaptersProject)
               && desktopProject.Contains("MERD.Avalonia.PluginAdapters", StringComparison.Ordinal)
               && !Directory.Exists(Path.Combine(root, "src", "MERD.Avalonia", "PluginAdapters")),
            "Native plug-in UI is not owned exclusively by the host adapter module.");
        Assert(!File.Exists(Path.Combine(root, "src", "MERD.Extensibility", "Services", "MerdHostContext.cs")),
            "The host service locator still exists after typed adapter migration.");
        var mainWindow = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Views", "MainWindow.axaml.cs"));
        var pluginUi = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Views", "PluginUiCoordinator.cs"));
        var desktopExport = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Services", "DesktopExportCoordinator.cs"));
        Assert(mainWindow.Contains("new PluginUiCoordinator", StringComparison.Ordinal)
            && pluginUi.Contains("exports.ExportAsync(contribution)", StringComparison.Ordinal)
            && desktopExport.Contains("conversion.ExportAsync(exporter, path", StringComparison.Ordinal)
            && !mainWindow.Contains("DocumentExporterSafety.ExportAtomicallyAsync", StringComparison.Ordinal)
            && mainWindow.Count(character => character == '\n') < 550,
            "The desktop UI bypasses the application import/export coordinator.");
    }

    static void CheckEditorPluginOwnership()
    {
        var root = FindRepositoryRoot();
        var editorRoot = Path.Combine(root, "src", "MERD.Editor.Tiptap", "src");
        var editor = File.ReadAllText(Path.Combine(editorRoot, "editor.ts"))
            .Replace("codeBlock: false", string.Empty, StringComparison.Ordinal);
        var styles = File.ReadAllText(Path.Combine(editorRoot, "styles.css"));
        var mapperFiles = Directory.EnumerateFiles(
            Path.Combine(root, "src", "MERD.Avalonia", "Editor"),
            "Tiptap*Mapper.cs");
        var mapper = string.Join(Environment.NewLine, mapperFiles.Select(File.ReadAllText));
        var presentation = File.ReadAllText(Path.Combine(root, "src", "MERD.Presentation", "ViewModels", "MainWindowViewModel.cs"));
        string[] plugInTokens =
        [
            "mathBlock", "inlineMath", "merdImage", "drawingBlock", "definitionBlock", "codeBlock",
        "antoniodim.merd.math", "antoniodim.merd.media", "antoniodim.merd.dictionary", "antoniodim.merd.code"
        ];
        foreach (var token in plugInTokens)
        {
            Assert(!editor.Contains(token, StringComparison.Ordinal), $"Core editor owns plug-in token '{token}'.");
            Assert(!mapper.Contains(token, StringComparison.Ordinal), $"Host mapper owns plug-in token '{token}'.");
            Assert(!presentation.Contains(token, StringComparison.Ordinal), $"Presentation owns plug-in token '{token}'.");
        }
        string[] plugInSelectors =
        [
            ".merd-math", ".merd-inline-math", ".merd-image", ".merd-drawing",
        ".merd-definition", ".merd-code-block", ".dictionary-reference"
        ];
        foreach (var selector in plugInSelectors)
        {
            Assert(!styles.Contains(selector, StringComparison.Ordinal),
                $"Core editor stylesheet owns plug-in selector '{selector}'.");
        }

        var editorRootFiles = Path.Combine(root, "src", "MERD.Avalonia", "Editor");
        Assert(File.ReadLines(Path.Combine(editorRootFiles, "NativeWebEditorGateway.cs")).Count() < 700
               && File.Exists(Path.Combine(editorRootFiles, "NativeWebEditorMessageRouter.cs"))
               && File.Exists(Path.Combine(editorRootFiles, "NativeWebEditorTransferCoordinator.cs"))
               && File.ReadLines(Path.Combine(editorRootFiles, "TiptapDocumentMapper.cs")).Count() < 550
               && File.Exists(Path.Combine(editorRootFiles, "TiptapPluginContentMapper.cs")),
            "Editor transport, routing, transfer, structural mapping, and plug-in mapping responsibilities were recombined.");

        foreach (var manifestPath in Directory.EnumerateFiles(
                     Path.Combine(root, "src", "MERD.Plugins"), "plugin.json", SearchOption.AllDirectories))
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (!manifest.RootElement.TryGetProperty("editorExtensions", out var extensions)) continue;
            var capabilities = manifest.RootElement.GetProperty("capabilities")
                .EnumerateArray().Select(item => item.GetString()).ToHashSet(StringComparer.Ordinal);
            Assert(capabilities.Contains("editor"), $"Editor extension does not declare editor capability: {manifestPath}");
            var packageRoot = Path.GetDirectoryName(manifestPath)!;
            foreach (var extension in extensions.EnumerateArray())
            {
                var script = extension.GetProperty("script").GetString()!;
                Assert(File.Exists(Path.Combine(packageRoot, "bundle", script)),
                    $"Editor extension script is not plug-in-owned: {manifestPath} -> {script}");
                if (extension.TryGetProperty("style", out var style))
                {
                    Assert(File.Exists(Path.Combine(packageRoot, "bundle", style.GetString()!)),
                        $"Editor extension style is not plug-in-owned: {manifestPath}");
                }
            }
        }
    }

    static Task<MerdPluginCatalog> LoadAsync(
        MerdPluginLoader loader,
        string root,
        MerdPluginRegistry registry,
        IMerdPluginSettingsStore settings,
        List<Exception> errors)
        => loader.LoadAsync(
                [new MerdPluginSource(root, MerdPluginOrigin.External)],
                new Version(0, 4, 0), registry, TestHostAdapters(), settings,
                (exception, _) => errors.Add(exception),
                pluginContextFactory: id =>
                {
                    var capabilities = new TrackingPluginCapabilities();
                    return new PluginContext(
                        id, capabilities, capabilities, capabilities, capabilities,
                        capabilities, capabilities, capabilities, CancellationToken.None);
                });

    static PluginHostAdapters TestHostAdapters()
    {
        var adapters = new ThrowingHostAdapters();
        return new PluginHostAdapters(adapters, adapters, adapters);
    }

    private sealed class ThrowingHostAdapters :
        IMerdPluginPanelAdapterRegistry,
        IMerdPluginFormatAdapterRegistry,
        IMerdPluginContentAdapterRegistry
    {
        public MerdPluginPanelInstance CreatePanel(string pluginId, string panelId, PluginContext context)
            => throw new NotSupportedException("UI adapters are not used by this test.");

        public IDocumentImporter CreateImporter(string pluginId, string adapterId)
            => throw new NotSupportedException("Importer adapters are not used by this test.");

        public IDocumentExporter CreateExporter(string pluginId, string adapterId)
            => throw new NotSupportedException("Exporter adapters are not used by this test.");

        public MerdDocumentBlockContribution CreateBlock(
            string pluginId,
            PluginHostContentContribution contribution)
            => throw new NotSupportedException("Content adapters are not used by this test.");
    }

    static void Register(
        MerdPluginRegistry registry,
        string id,
        IMerdContributionProvider provider,
        MerdPluginOrigin origin = MerdPluginOrigin.External)
        => registry.Register(
            new MerdPluginMetadata(id, id, "architecture-checks", new Version(1, 0)),
            origin,
            "test-package",
            ["commands", "menus", "toolbar", "panels", "importers", "exporters", "document-content", "state", "editor", "file-drop"],
            provider);

    static string CreateTemporaryDirectory(string prefix)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    static void DeletePluginTestDirectory(string path)
        => TestDirectories.Schedule(path);

    static void WriteTestPluginPackage(
        string root,
        string folder,
        string id,
        Type implementationType,
        bool copyAssembly = true,
        string? entryType = null,
        string minimumMerdVersion = "0.4.0",
        string origin = "external")
    {
        var package = Path.Combine(root, folder);
        Directory.CreateDirectory(package);
        var assemblyPath = implementationType.Assembly.Location;
        var assemblyName = Path.GetFileName(assemblyPath);
        if (copyAssembly) File.Copy(assemblyPath, Path.Combine(package, assemblyName));
        File.WriteAllText(Path.Combine(package, "plugin.json"), JsonSerializer.Serialize(new
        {
            manifestVersion = 1,
            id,
            name = id,
            author = "architecture-checks",
            version = "1.0.0",
            minimumMerdVersion,
            origin,
            entryPoint = new { assembly = assemblyName, type = entryType ?? implementationType.FullName },
            capabilities = typeof(IPluginLifecycle).IsAssignableFrom(implementationType)
                ? TestCapabilities.Lifecycle
                : TestCapabilities.Commands
        }));
    }

    static void WriteJsonEntry(ZipArchive archive, string name, JsonNode value)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(value.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "MERD.sln"))) current = current.Parent;
        return current?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    static JsonSerializerOptions JsonOptions()
        => new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 128 };

    static PluginBlock PluginImage(Guid assetId) => new()
    {
        PluginId = "antoniodim.merd.media",
        TypeId = "image",
        SchemaVersion = 1,
        Data = Payload(new JsonObject { ["assetId"] = assetId.ToString("D") }),
        AssetIds = [assetId],
        Fallback = new PluginContentFallback { Label = "Image" }
    };

    static DocumentNode WithBlocks(DocumentNode pageNode, params DocumentBlock[] blocks)
        => pageNode with { Page = pageNode.Page! with { Blocks = [.. blocks] } };

    static MerdProject WithFirstPageBlocks(MerdProject project, params DocumentBlock[] blocks)
    {
        var replaced = false;
        DocumentNode Replace(DocumentNode node)
        {
            if (!replaced && node.Page is not null)
            {
                replaced = true;
                return WithBlocks(node, blocks);
            }

            if (node.Children.IsDefaultOrEmpty) return node;
            var children = node.Children.Select(Replace).ToImmutableArray();
            return children.SequenceEqual(node.Children) ? node : node with { Children = children };
        }

        return project with { Document = project.Document with { Nodes = project.Document.Nodes.Select(Replace).ToImmutableArray() } };
    }

    static JsonObject PluginRequirement(string pluginId, string typeId, string scope) => new()
    {
        ["pluginId"] = pluginId,
        ["typeId"] = typeId,
        ["schemaVersion"] = 1,
        ["inline"] = scope == "inline",
        ["scope"] = scope
    };

    static byte[] ReadAssetBytes(ProjectAsset asset)
    {
        if (asset.Content.TryGetMemory() is { } memory) return memory.ToArray();
        using var stream = asset.Content.OpenReadAsync().AsTask().GetAwaiter().GetResult();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void AssertThrows<TException>(Action action, string message) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

    private sealed class AddPageCommand : IDocumentCommand<DocumentNode>
    {
        public bool ChangesStructure => true;

        public DocumentCommandResult<DocumentNode> Execute(MerdProject project)
        {
            var chapter = project.Document.Nodes.FirstOrDefault(node => node.IsContainer);
            if (chapter is null)
            {
                return DocumentCommandResult<DocumentNode>.Failure(project, "No chapter is available.");
            }
            var page = DocumentNode.PageNode("Command page");
            var index = project.Document.Nodes.IndexOf(chapter);
            var updated = chapter with { Children = chapter.Children.Add(page) };
            var candidate = project with { Document = project.Document with { Nodes = project.Document.Nodes.SetItem(index, updated) } };
            return DocumentCommandResult<DocumentNode>.Success(candidate, page);
        }

    }

    private sealed class MutateThenFailCommand : IDocumentCommand<bool>
    {
        public DocumentCommandResult<bool> Execute(MerdProject project)
        {
            var candidate = project with { Document = project.Document with { Title = "This mutation must be discarded" } };
            return DocumentCommandResult<bool>.Failure(candidate, "Expected failure.");
        }
    }

    sealed class InvalidDocumentImporter : IDocumentImporter
    {
        public IReadOnlyCollection<string> SupportedExtensions { get; } = [".fixture"];

        public Task<MerdProject> ImportAsync(string path, CancellationToken cancellationToken = default)
        {
            var page = DocumentNode.PageNode("Invalid") with
            {
                Page = new PageContent { Settings = new PageSettings { WidthMm = double.NaN } }
            };
            return Task.FromResult(new MerdProject
            {
                Document = new MerdDocument { Title = "Invalid", Nodes = [DocumentNode.Chapter("Chapter") with { Children = [page] }] }
            });
        }
    }

    sealed class FixedAssetFileReader(AssetFileContent content) : IAssetFileReader
    {
        public Task<AssetFileContent> ReadAsync(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(content);
    }

    sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }

    sealed class CountingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    sealed class MutatingFailingRepository : IProjectRepository
    {
        public Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
        {
            project = project with
            {
                Document = project.Document with { Title = "Mutated local value" },
                Assets = project.Assets.Clear()
            };
            throw new IOException("Expected persistence failure.");
        }
    }

    sealed class CallbackRepository(Action onSave) : IProjectRepository
    {
        public Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
        {
            onSave();
            return Task.CompletedTask;
        }
    }

    sealed class MutatingExporter : IDocumentExporter
    {
        public IReadOnlyCollection<string> SupportedExtensions { get; } = [".mutating"];

        public Task ExportAsync(MerdProject project, string path, CancellationToken cancellationToken = default)
        {
            project = project with { Document = project.Document with { Title = "Mutated local value" } };
            File.WriteAllText(path, "exported");
            return Task.CompletedTask;
        }
    }

    sealed class BlockingStateCoordinator : IDocumentStateCoordinator
    {
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _flushCount;

        public TaskCompletionSource<bool> FirstFlushStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Register(Func<CancellationToken, Task> flushParticipant) { }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _flushCount) != 1) return;
            FirstFlushStarted.TrySetResult(true);
            await _release.Task.WaitAsync(cancellationToken);
        }

        public void ReleaseFirstFlush() => _release.TrySetResult(true);
    }

    sealed class RecordingEditorGateway : IPageEditorGateway
    {
        public bool IsAttached => true;
        public Guid? LastPageId { get; private set; }
        public event EventHandler? ContentChanged { add { } remove { } }
        public event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted { add { } remove { } }
        public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<MerdEditorPluginMessageEventArgs>? MessageReceived { add { } remove { } }

        public void ShowPage(PageContent page, DocumentSnapshot snapshot) => LastPageId = page.Id;
        public void Clear() => LastPageId = null;
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Focus() { }
        public void InsertContent(
            JsonObject node,
            JsonObject? assets = null,
            MerdEditorInsertionPlacement placement = MerdEditorInsertionPlacement.Selection)
        { }
        public void ExecuteCommand(string command, object? argument = null) { }
        public void SetZoom(double zoomFactor) { }
        public void Send(string pluginId, string messageType, JsonNode? payload = null, int contractVersion = 1) { }
    }

    sealed class TestAppPaths(string root) : IAppPaths
    {
        public string LogsDirectory => Path.Combine(root, "logs");
        public string CacheDirectory => Path.Combine(root, "cache");
        public string PluginsDirectory => Path.Combine(root, "plugins");
        public string PluginSettingsPath => Path.Combine(root, "plugin-settings.json");
        public string RecoveryDirectory => Path.Combine(root, "recovery");
    }

    sealed class EmptyProvider : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry) { }
    }

    sealed class CommandProvider(string id, int order) : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
            => registry.AddCommand(new MerdCommandContribution(id, id, _ => ValueTask.CompletedTask, Order: order));
    }

    sealed class ThrowingContributionProvider : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
        {
            registry.AddCommand(new MerdCommandContribution("failing.command", "Fail", _ => ValueTask.CompletedTask));
            throw new InvalidOperationException("Expected registration failure.");
        }
    }

    sealed class OrderedProvider : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
        {
            registry.AddCommand(new MerdCommandContribution("command.b", "B", _ => ValueTask.CompletedTask, Order: 20));
            registry.AddCommand(new MerdCommandContribution("command.a", "A", _ => ValueTask.CompletedTask, Order: 10));
        }
    }

    sealed class EditorNodeProvider(string typeId, string editorNodeType) : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
            => registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                $"test.{typeId}", typeId, 1, editorNodeType,
                block => new JsonObject { ["type"] = editorNodeType, ["attrs"] = block.Data.DeepClone() },
                node => new PluginBlock { TypeId = typeId, Data = Payload(node.DeepClone().AsObject()) }));
    }

    sealed class DictionaryDefinitionProvider : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
            => registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "antoniodim.merd.dictionary.definition", "definition", 1, "definitionBlock",
                ToEditorNodeWithContext: DefinitionContentAdapter.ToEditor,
                FromEditorNodeWithContext: DefinitionContentAdapter.FromEditor));
    }

    sealed class FileDropProvider(string id, string extension) : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
            => registry.AddFileDropHandler(new MerdFileDropContribution(
                id, [extension], (_, _) => ValueTask.CompletedTask));
    }

    sealed class MigrationProvider : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
            => registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "test.migration.block", "block", 2, MinimumReadableSchemaVersion: 1,
                Migrate: (_, _) => throw new InvalidDataException("Expected migration failure.")));
    }

    sealed class MemoryPluginSettingsStore(MerdPluginSettings? initial = null) : IMerdPluginSettingsStore
    {
        private MerdPluginSettings _settings = initial ?? new MerdPluginSettings();
        public Task<MerdPluginSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_settings);
        public Task SaveAsync(MerdPluginSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return Task.CompletedTask;
        }
    }

    static class TestDirectories
    {
        private static readonly List<string> Pending = [];

        public static void Schedule(string path) => Pending.Add(path);

        public static void Cleanup()
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            foreach (var path in Pending)
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
            Pending.Clear();
        }
    }

    private sealed class TrackingPluginCapabilities :
        IPluginDocumentCapability,
        IPluginEditorCapability,
        IPluginAssetCapability,
        IPluginInteractionCapability,
        IPluginSettingsCapability,
        IPluginLogger,
        IPluginClock,
        IDisposable
    {
        public int DisposeCount { get; private set; }
        public bool IsPageSelected => false;
        public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch;
        public event EventHandler<PluginDocumentChangedEventArgs>? Changed;
        public event EventHandler<PluginEditorMessageReceivedEventArgs>? MessageReceived;

        public ValueTask<PluginDocumentSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(new PluginDocumentSnapshot(
                Guid.NewGuid(), "Test", 0, null, [], []));
        public ValueTask<PluginOperationResult> ExecuteAsync(PluginDocumentRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(PluginOperationResult.Success());
        public ValueTask<PluginOperationResult> ExecuteAsync(PluginEditorRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(PluginOperationResult.Success());
        public ValueTask<PluginAssetInfo?> FindAsync(Guid assetId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<PluginAssetInfo?>(null);
        public ValueTask<Stream?> OpenReadAsync(Guid assetId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<Stream?>(null);
        public ValueTask<PluginOperationResult<Guid>> ImportAsync(PluginAssetImportRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(PluginOperationResult.Failure<Guid>("Not available."));
        public ValueTask<string?> PromptAsync(PluginPromptRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(null);
        public ValueTask<string?> PickFileAsync(PluginFilePickerRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(null);
        public ValueTask ShowInfoAsync(string message, string title = "MERD", CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
        public ValueTask<bool> ConfirmAsync(string message, string title = "MERD", CancellationToken cancellationToken = default)
            => ValueTask.FromResult(false);
        public ValueTask ShowPanelAsync(string panelId, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(null);
        public ValueTask SetAsync(string key, string? value, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void LogError(Exception exception, string message) { }
        public void Dispose()
        {
            DisposeCount++;
            Changed = null;
            MessageReceived = null;
        }
    }

    static class TestCapabilities
    {
        public static readonly string[] Commands = ["commands"];
        public static readonly string[] Lifecycle = ["commands", "lifecycle"];
    }
}
