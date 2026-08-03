using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Assets;
using MERD.Domain.Validation;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Documents;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.Infrastructure.Storage;
using MERD.ImportExport.Markdown;
using MERD.Presentation.Abstractions;
using MERD.Presentation.Services;
using MERD.TestPlugin;

var checks = new (string Name, Action Run)[]
{
    ("manifest-backed origin", CheckExplicitOrigin),
    ("registry collisions and rollback", CheckRegistryIsolation),
    ("registry ordering and editor node protection", CheckRegistryValidation),
    ("service registration collision", CheckServiceCollision),
    ("opaque plug-in data round-trip", CheckOpaqueDataRoundTrip),
    ("failed content migration preserves data", CheckMigrationFailure),
    ("native content projection compatibility", CheckNativeProjection),
    ("plug-in requirement inventory", CheckPluginRequirements),
    ("external package discovery", CheckExternalPackageDiscovery),
    ("invalid plug-in packages are isolated", CheckInvalidPluginPackages),
    ("plug-in compatibility and disable settings", CheckPluginCompatibilityAndSettings),
    ("plug-in initialization rollback", CheckPluginInitializationRollback),
    ("missing plug-in and directory recovery", CheckPluginDirectoryRecovery),
    ("Lectern state migration removes local paths", CheckLecternStateMigration),
    ("package round-trip without plug-in", CheckPackageRoundTrip),
    ("package writer limits", CheckPackageWriterLimits),
    ("domain numeric validation", CheckDomainNumericValidation),
    ("import validation before session replacement", CheckImportValidation),
    ("asset preparation is transactional", CheckAssetPreparation),
    ("page-scoped asset inventory", CheckPageScopedAssets),
    ("document recovery lifecycle", CheckDocumentRecoveryLifecycle),
    ("failed save preserves live session", CheckFailedSavePreservesSession),
    ("concurrent edits remain dirty after save", CheckConcurrentEditDuringSave),
    ("latest navigation request wins", CheckLatestNavigationWins),
    ("operation cancellation is preserved", CheckCancellationPropagation),
    ("export uses an isolated snapshot", CheckExportSnapshotIsolation),
    ("editor load payload excludes asset bytes", CheckEditorLoadPayloadExcludesAssets),
    ("editor mapping rejects lossy content", CheckEditorMappingRejectsLossyContent),
    ("atomic export with sidecar artifacts", CheckAtomicSidecarExport),
    ("project dependency boundaries", CheckProjectBoundaries),
    ("editor plug-in ownership boundaries", CheckEditorPluginOwnership)
};

var exitCode = 0;
foreach (var check in checks)
{
    try
    {
        check.Run();
        Console.WriteLine($"PASS {check.Name}");
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"FAIL {check.Name}: {exception}");
        exitCode = 1;
        break;
    }
}
TestDirectories.Cleanup();
return exitCode;

static void CheckExplicitOrigin()
{
    var registry = new MerdPluginRegistry();
    Register(registry, "test.origin", new EmptyProvider(), MerdPluginOrigin.Native);
    Assert(registry.Plugins.Single().Origin == MerdPluginOrigin.Native,
        "Origin must come from discovery, not author or folder naming.");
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

static void CheckServiceCollision()
{
    var services = new MerdServiceProvider();
    services.Add<string>("host");
    AssertThrows<InvalidOperationException>(() => services.Add<string>("collision"),
        "Duplicate services must fail.");
}

static void CheckOpaqueDataRoundTrip()
{
    DocumentBlock block = new PluginBlock
    {
        PluginId = "com.example.flowchart",
        TypeId = "flowchart",
        SchemaVersion = 3,
        Data = new JsonObject
        {
            ["nodes"] = new JsonArray(new JsonObject { ["id"] = "a", ["future"] = 42 }),
            ["unknown"] = new JsonObject { ["enabled"] = true }
        },
        Fallback = new PluginContentFallback
        {
            Label = "Flowchart",
            PlainText = "A -> B",
            ExtensionData = new Dictionary<string, JsonElement>
            {
                ["futureFallback"] = JsonSerializer.SerializeToElement(new { mode = "preview" })
            }
        },
        ExtensionData = new Dictionary<string, JsonElement>
        {
            ["futureMetadata"] = JsonSerializer.SerializeToElement(new { enabled = true })
        }
    };
    var restored = RoundTrip(block) as PluginBlock;
    Assert(restored is not null && JsonNode.DeepEquals(((PluginBlock)block).Data, restored.Data),
        "Opaque block data changed.");
    Assert(restored!.ExtensionData?.ContainsKey("futureMetadata") == true
        && restored.Fallback?.ExtensionData?.ContainsKey("futureFallback") == true,
        "Unknown block metadata changed.");

    var inline = new InlineRun
    {
        PluginContent = new PluginInlineContent
        {
            PluginId = "com.example.citation",
            TypeId = "citation",
            SchemaVersion = 2,
            Data = new JsonObject { ["future"] = new JsonArray(1, 2, 3) }
        }
    };
    Assert(JsonNode.DeepEquals(inline.PluginContent.Data, RoundTrip(inline).PluginContent!.Data),
        "Opaque inline data changed.");
}

static void CheckMigrationFailure()
{
    var plugin = new PluginBlock
    {
        PluginId = "test.migration",
        TypeId = "block",
        SchemaVersion = 1,
        Data = new JsonObject { ["preserve"] = 42 }
    };
    var page = DocumentNode.PageNode("Page");
    page.Page!.Blocks = [plugin];
    var project = new MerdProject { Document = new MerdDocument { Nodes = [page] } };
    var registry = new MerdPluginRegistry();
    Register(registry, "test.migration", new MigrationProvider());
    registry.Seal();
    PluginContentMigration.Apply(project, registry);
    Assert(plugin.SchemaVersion == 1 && plugin.Data["preserve"]?.GetValue<int>() == 42,
        "Failed migration changed opaque data.");
}

static void CheckNativeProjection()
{
    var registry = new MerdPluginRegistry();
    Register(registry, "test.projection", new NativeProjectionProvider());
    registry.Seal();
    var page = DocumentNode.PageNode("Page");
    page.Page!.Blocks =
    [
        new MathBlock { Latex = "x^2", Alignment = BlockAlignment.Center },
        new ParagraphBlock
        {
            Runs = [new InlineRun { MathLatex = "n", Style = new TextStyle { Bold = true } }]
        }
    ];
    var project = new MerdProject { Document = new MerdDocument { Nodes = [page] } };
    var persisted = PluginContentProjection.CreatePersistableProject(project, registry);
    Assert(persisted.Document.FindFirstPage()!.Page!.Blocks.OfType<PluginBlock>().Single().PluginId == "test.projection",
        "Native block was not projected.");
    PluginContentProjection.Materialize(persisted, registry);
    Assert(persisted.Document.FindFirstPage()!.Page!.Blocks.OfType<MathBlock>().Single().Latex == "x^2",
        "Projected content was not materialized.");
}

static void CheckPluginRequirements()
{
    var page = DocumentNode.PageNode("Page");
    page.Page!.Blocks =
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
    ];
    var document = new MerdDocument
    {
        Nodes = [page],
        PluginStates =
        [
            new PluginDocumentState
            {
                PluginId = "com.example.state", TypeId = "workspace", SchemaVersion = 4,
                Data = new JsonObject { ["future"] = true }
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

static void CheckExternalPackageDiscovery()
{
    var root = CreateTemporaryDirectory("merd-external-plugin");
    try
    {
        WriteTestPluginPackage(root, "valid", "test.external", typeof(ValidTestPlugin));
        var store = new MemoryPluginSettingsStore();
        var errors = new List<Exception>();
        using (var discoveryLoader = new MerdPluginLoader())
        using (var discovery = Load(discoveryLoader, root, new MerdPluginRegistry(), store, errors))
        {
            Assert(discovery.Entries.Single().State == MerdPluginState.Disabled,
                "An untrusted external package activated by default.");
            discovery.SetEnabledAsync("test.external", true).GetAwaiter().GetResult();
        }

        errors.Clear();
        var registry = new MerdPluginRegistry();
        using var loader = new MerdPluginLoader();
        using var catalog = Load(loader, root, registry, store, errors);
        Assert(errors.Count == 0 && catalog.Entries.Single().State == MerdPluginState.Active,
            errors.FirstOrDefault()?.ToString() ?? "Explicitly trusted external package did not activate.");
        registry.Seal();
        Assert(registry.TryGetCommand("test.fixture.command", out _), "External contribution is missing.");

        File.AppendAllText(Path.Combine(root, "valid", "plugin.json"), Environment.NewLine);
        using var changedLoader = new MerdPluginLoader();
        using var changed = Load(changedLoader, root, new MerdPluginRegistry(), store, []);
        Assert(changed.Entries.Single().State == MerdPluginState.Disabled,
            "A changed external package retained trust without confirmation.");
    }
    finally { DeletePluginTestDirectory(root); }
}

static void CheckInvalidPluginPackages()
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
        using (var discoveryLoader = new MerdPluginLoader())
        using (var discovery = Load(discoveryLoader, root, new MerdPluginRegistry(), store, errors))
        {
            discovery.SetEnabledAsync("test.missing-assembly", true).GetAwaiter().GetResult();
            discovery.SetEnabledAsync("test.missing-entry", true).GetAwaiter().GetResult();
        }
        var registry = new MerdPluginRegistry();
        using var loader = new MerdPluginLoader();
        using var catalog = Load(loader, root, registry, store, errors);
        Assert(errors.Count >= 4, "Invalid packages were not all logged.");
        Assert(catalog.Entries.Count == 2 && catalog.Entries.All(item => item.State == MerdPluginState.Failed),
            "Loadable manifests with invalid entry assemblies/types were not recorded as failed.");
        registry.Seal();
    }
    finally { DeletePluginTestDirectory(root); }
}

static void CheckPluginCompatibilityAndSettings()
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
        using var loader = new MerdPluginLoader();
        var catalog = Load(loader, root, registry, store, errors);
        Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.incompatible").State == MerdPluginState.Incompatible,
            "Incompatible plug-in was not isolated.");
        Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.disabled").State == MerdPluginState.Disabled,
            "Disabled plug-in was activated.");
        Assert(catalog.Entries.Count(item => item.Metadata.Id == "test.duplicate") == 1 && errors.Count >= 2,
            "Duplicate identifier was not rejected and logged.");
        catalog.SetEnabledAsync("test.disabled", true).GetAwaiter().GetResult();
        Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.disabled").RestartRequired,
            "Configuration change took effect without restart.");
    }
    finally { DeletePluginTestDirectory(root); }
}

static void CheckPluginInitializationRollback()
{
    var root = CreateTemporaryDirectory("merd-plugin-init");
    try
    {
        WriteTestPluginPackage(root, "failing", "test.lifecycle", typeof(FailingLifecyclePlugin));
        var store = new MemoryPluginSettingsStore();
        var errors = new List<Exception>();
        using (var discoveryLoader = new MerdPluginLoader())
        using (var discovery = Load(discoveryLoader, root, new MerdPluginRegistry(), store, errors))
        {
            discovery.SetEnabledAsync("test.lifecycle", true).GetAwaiter().GetResult();
        }
        errors.Clear();
        var registry = new MerdPluginRegistry();
        using var loader = new MerdPluginLoader();
        using var catalog = Load(loader, root, registry, store, errors);
        Assert(catalog.Entries.Single().State == MerdPluginState.Failed && registry.Commands.Count == 0,
            "Initialization failure did not roll back contributions.");
        Assert(errors.Count == 1, "Initialization failure was not logged exactly once.");
        registry.Seal();
    }
    finally { DeletePluginTestDirectory(root); }
}

static void CheckPluginDirectoryRecovery()
{
    var root = CreateTemporaryDirectory("merd-plugin-directories");
    try
    {
        var missing = Path.Combine(root, "created");
        var invalidDirectory = Path.Combine(root, "a-file");
        File.WriteAllText(invalidDirectory, "file");
        var errors = new List<Exception>();
        using var loader = new MerdPluginLoader();
        var catalog = loader.LoadAsync(
                [
                    new MerdPluginSource(missing, MerdPluginOrigin.External, true),
                    new MerdPluginSource(invalidDirectory, MerdPluginOrigin.External, true)
                ],
                new Version(0, 4, 0),
                new MerdPluginRegistry(),
                new MerdServiceProvider(),
                new MemoryPluginSettingsStore(new MerdPluginSettings
                {
                    Enabled = new Dictionary<string, bool>(StringComparer.Ordinal) { ["test.removed"] = true }
                }),
                (exception, _) => errors.Add(exception))
            .GetAwaiter().GetResult();
        Assert(Directory.Exists(missing) && catalog.Entries.Count == 0,
            "Missing directory was not created safely.");
        Assert(errors.Count >= 2, "Directory error or removed plug-in was not logged.");
    }
    finally { DeletePluginTestDirectory(root); }
}

static void CheckLecternStateMigration()
{
    var root = CreateTemporaryDirectory("merd-v4");
    var path = Path.Combine(root, "legacy.merd");
    try
    {
        var document = MerdDocument.CreateNew("Legacy");
        var json = JsonSerializer.SerializeToNode(document, JsonOptions())!.AsObject();
        json["formatVersion"] = 4;
        json.Remove("pluginStates");
        json["lectern"] = new JsonObject
        {
            ["pdfPath"] = "legacy.pdf", ["pdfFileName"] = "legacy.pdf", ["pageNumber"] = 3,
            ["pageOffsetRatio"] = 0.25, ["zoomPercent"] = 125,
            ["futureLecternProperty"] = new JsonObject { ["preserve"] = true }
        };
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            WriteJsonEntry(archive, "document.json", json);
            WriteJsonEntry(archive, "manifest.json", new JsonObject
            {
                ["format"] = MerdDocument.FormatIdentifier, ["version"] = 4,
                ["documentId"] = document.Id, ["title"] = document.Title,
                ["documentEntry"] = "document.json", ["savedUtc"] = DateTimeOffset.UtcNow,
                ["assets"] = new JsonArray(), ["plugins"] = new JsonArray()
            });
        }
        var repository = new MerdPackageRepository();
        var migrated = repository.LoadAsync(path).GetAwaiter().GetResult();
        var state = migrated.Document.PluginStates.Single();
        Assert(migrated.Document.FormatVersion == MerdDocument.CurrentFormatVersion
            && state.PluginId == "antoniodim.merd.lectern" && state.TypeId == "state"
            && state.SchemaVersion == 2
            && !state.Data.ContainsKey("pdfPath")
            && state.Data["pageNumber"]?.GetValue<int>() == 3
            && state.Data["futureLecternProperty"]?["preserve"]?.GetValue<bool>() == true,
            "Legacy Lectern state retained a local path or lost compatible data.");
        repository.SaveAsync(path, migrated).GetAwaiter().GetResult();
        Assert(JsonNode.DeepEquals(state.Data, repository.LoadAsync(path).GetAwaiter().GetResult().Document.PluginStates.Single().Data),
            "Migrated state changed after save.");
    }
    finally { Directory.Delete(root, true); }
}

static void CheckPackageRoundTrip()
{
    var root = CreateTemporaryDirectory("merd-package");
    var path = Path.Combine(root, "roundtrip.merd");
    try
    {
        var opaque = new JsonObject { ["future"] = new JsonObject { ["value"] = 42 } };
        var page = DocumentNode.PageNode("Page");
        page.Page!.Blocks =
        [
            new PluginBlock
            {
                PluginId = "com.example.unknown", TypeId = "diagram", SchemaVersion = 7,
                Data = opaque.DeepClone().AsObject(),
                Fallback = new PluginContentFallback { Label = "Diagram", PlainText = "A -> B" }
            }
        ];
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
                        Data = opaque.DeepClone().AsObject()
                    }
                ]
            }
        };
        var repository = new MerdPackageRepository();
        repository.SaveAsync(path, project).GetAwaiter().GetResult();
        using (var archive = ZipFile.OpenRead(path))
        using (var reader = new StreamReader(archive.GetEntry("manifest.json")!.Open()))
        {
            var manifest = JsonNode.Parse(reader.ReadToEnd())!.AsObject();
            Assert(!manifest.ContainsKey("originalPath"),
                "The package manifest disclosed the local save path.");
        }
        var loaded = repository.LoadAsync(path).GetAwaiter().GetResult();
        Assert(JsonNode.DeepEquals(opaque, loaded.Document.FindFirstPage()!.Page!.Blocks.OfType<PluginBlock>().Single().Data)
            && JsonNode.DeepEquals(opaque, loaded.Document.PluginStates.Single().Data),
            "Unknown plug-in data changed after package load.");
        repository.SaveAsync(path, loaded).GetAwaiter().GetResult();
        var reopened = repository.LoadAsync(path).GetAwaiter().GetResult();
        Assert(JsonNode.DeepEquals(opaque, reopened.Document.PluginStates.Single().Data),
            "Unknown plug-in state changed after package re-save.");
    }
    finally { Directory.Delete(root, true); }
}

static void CheckPackageWriterLimits()
{
    var root = CreateTemporaryDirectory("merd-package-limits");
    try
    {
        var project = MerdProject.CreateNew("Limits");
        for (var index = 0; index <= DomainRules.MaxAssets; index++)
        {
            var id = Guid.NewGuid();
            project.Assets.Add(id, new ProjectAsset
            {
                Id = id,
                FileName = $"asset-{index}.bin",
                MediaType = "application/octet-stream",
                Data = []
            });
        }
        AssertThrows<InvalidDataException>(
            () => new MerdPackageRepository().SaveAsync(Path.Combine(root, "too-many.merd"), project).GetAwaiter().GetResult(),
            "The writer accepted a project that exceeds the reader's package-entry limits.");
    }
    finally { Directory.Delete(root, true); }
}

static void CheckDomainNumericValidation()
{
    var project = MerdProject.CreateNew("Numeric validation");
    project.Document.FindFirstPage()!.Page!.Settings.WidthMm = double.NaN;
    project.Document.Settings.DefaultFontSizePt = double.PositiveInfinity;
    Assert(DomainRules.Validate(project).Count >= 2,
        "Non-finite document measurements passed domain validation.");
}

static void CheckImportValidation()
{
    var session = new DocumentSession();
    var original = session.Project;
    var coordinator = new ImportExportCoordinator([new InvalidDocumentImporter()], [], session);
    var result = coordinator.ImportAsync("invalid.fixture").GetAwaiter().GetResult();
    Assert(!result.Succeeded && ReferenceEquals(session.Project, original),
        "An invalid imported aggregate replaced the active document session.");
}

static void CheckAssetPreparation()
{
    var session = new DocumentSession();
    var service = new AssetService(
        session,
        new FixedAssetFileReader(new AssetFileContent("sample.pdf", "application/pdf", [1, 2, 3])));
    var prepared = service.PrepareFileAsync("sample.pdf").GetAwaiter().GetResult();
    Assert(session.Project.Assets.Count == 0 && !session.IsDirty,
        "Preparing an asset changed the active document before the caller committed it.");

    service.CommitPrepared(prepared);
    Assert(session.Project.Assets.ContainsKey(prepared.Id) && session.IsDirty,
        "Committing a prepared asset did not update the document session.");

    var tampered = new ProjectAsset
    {
        Id = Guid.NewGuid(),
        FileName = "tampered.pdf",
        MediaType = "application/pdf",
        Sha256 = prepared.Sha256,
        Data = [9]
    };
    AssertThrows<InvalidDataException>(
        () => service.CommitPrepared(tampered),
        "Asset commit accepted content that did not match its checksum.");
}

static void CheckPageScopedAssets()
{
    var first = DocumentNode.PageNode("First");
    var second = DocumentNode.PageNode("Second");
    var firstId = Guid.NewGuid();
    var secondId = Guid.NewGuid();
    first.Page!.Blocks = [new ImageBlock { AssetId = firstId }];
    second.Page!.Blocks = [new ImageBlock { AssetId = secondId }];
    var scoped = DocumentAssetReferences.Collect(first.Page);
    Assert(scoped.SetEquals([firstId]) && !scoped.Contains(secondId),
        "A page asset inventory included assets belonging only to another page.");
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
    var project = MerdProject.CreateNew("Original");
    var assetId = Guid.NewGuid();
    project.Assets.Add(assetId, new ProjectAsset
    {
        Id = assetId,
        FileName = "unused.bin",
        Data = [1, 2, 3]
    });
    var originalModifiedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    project.Document.ModifiedUtc = originalModifiedUtc;
    session.Replace(project, path: null, isDirty: true);

    var service = new DocumentService(
        session,
        new MutatingFailingRepository(),
        new FixedClock(originalModifiedUtc.AddDays(1)));
    var result = service.SaveAsync("failed.merd").GetAwaiter().GetResult();

    Assert(!result.Succeeded
        && session.IsDirty
        && session.CurrentPath is null
        && session.Project.Document.Title == "Original"
        && session.Project.Document.ModifiedUtc == originalModifiedUtc
        && session.Project.Assets.ContainsKey(assetId),
        "A failed save changed the active document session.");
}

static void CheckConcurrentEditDuringSave()
{
    var session = new DocumentSession();
    session.Replace(MerdProject.CreateNew("Concurrent"), path: null, isDirty: true);
    var repository = new CallbackRepository(() => session.MarkDirty());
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
    project.Document.Nodes.Add(second);
    var session = new DocumentSession();
    session.Replace(project, path: null, isDirty: false);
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
        var project = MerdProject.CreateNew("Original");
        var assetId = Guid.NewGuid();
        project.Assets.Add(assetId, new ProjectAsset
        {
            Id = assetId,
            FileName = "original.bin",
            MediaType = "application/octet-stream",
            Data = [1, 2, 3]
        });
        session.Replace(project, path: null, isDirty: true);
        var coordinator = new ImportExportCoordinator([], [new MutatingExporter()], session);
        var result = coordinator.ExportAsync(Path.Combine(root, "document.mutating")).GetAwaiter().GetResult();
        Assert(result.Succeeded
            && session.Project.Document.Title == "Original"
            && session.Project.Assets[assetId].Data.SequenceEqual(new byte[] { 1, 2, 3 }),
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
    project.Assets.Add(assetId, new ProjectAsset
    {
        Id = assetId,
        FileName = "large.bin",
        MediaType = "application/octet-stream",
        Data = new byte[4 * 1024 * 1024]
    });
    var page = project.Document.FindFirstPage()!.Page!;
    page.Blocks =
    [
        new PluginBlock
        {
            PluginId = "test.transfer",
            TypeId = "transfer",
            SchemaVersion = 1,
            Data = [],
            AssetIds = [assetId]
        }
    ];

    var payload = mapper.CreateLoadPayload(page, project);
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

static JsonObject EditorDocument(JsonObject block)
    => new()
    {
        ["type"] = "doc",
        ["content"] = new JsonArray(block)
    };

static void CheckAtomicSidecarExport()
{
    var root = CreateTemporaryDirectory("merd-export");
    try
    {
        var project = MerdProject.CreateNew("Export");
        var assetId = Guid.NewGuid();
        project.Assets.Add(assetId, new ProjectAsset
        {
            Id = assetId,
            FileName = "image.png",
            MediaType = "image/png",
            Data = [1, 2, 3]
        });
        project.Document.FindFirstPage()!.Page!.Blocks = [new ImageBlock { AssetId = assetId }];
        var target = Path.Combine(root, "export.md");
        DocumentExporterSafety.ExportAtomicallyAsync(new MarkdownExporter(), project, target).GetAwaiter().GetResult();
        var markdown = File.ReadAllText(target);
        Assert(markdown.Contains("export_assets/", StringComparison.Ordinal)
            && Directory.EnumerateFiles(Path.Combine(root, "export_assets")).Count() == 1
            && !markdown.Contains(".tmp_assets", StringComparison.Ordinal),
            "Atomic Markdown export did not commit its sidecar asset directory consistently.");
    }
    finally { Directory.Delete(root, true); }
}

static void CheckProjectBoundaries()
{
    var root = FindRepositoryRoot();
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
        Assert(manifest.RootElement.GetProperty("version").GetString() == "0.1.0",
            $"Plug-in does not declare its independent initial version: {manifestPath}");
    }
    var domainProject = File.ReadAllText(Path.Combine(root, "src", "MERD.Domain", "MERD.Domain.csproj"));
    Assert(!domainProject.Contains("Avalonia", StringComparison.OrdinalIgnoreCase)
        && !domainProject.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase),
        "Domain depends on UI or infrastructure.");
    var mainWindow = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Views", "MainWindow.axaml.cs"));
    Assert(mainWindow.Contains("_conversion.ExportAsync(exporter, path)", StringComparison.Ordinal)
        && !mainWindow.Contains("DocumentExporterSafety.ExportAtomicallyAsync", StringComparison.Ordinal),
        "The desktop UI bypasses the application import/export coordinator.");
}

static void CheckEditorPluginOwnership()
{
    var root = FindRepositoryRoot();
    var editorRoot = Path.Combine(root, "src", "MERD.Editor.Tiptap", "src");
    var editor = File.ReadAllText(Path.Combine(editorRoot, "editor.ts"))
        .Replace("codeBlock: false", string.Empty, StringComparison.Ordinal);
    var styles = File.ReadAllText(Path.Combine(editorRoot, "styles.css"));
    var mapper = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Editor", "TiptapDocumentMapper.cs"));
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

static MerdPluginCatalog Load(
    MerdPluginLoader loader,
    string root,
    MerdPluginRegistry registry,
    IMerdPluginSettingsStore settings,
    List<Exception> errors)
    => loader.LoadAsync(
            [new MerdPluginSource(root, MerdPluginOrigin.External)],
            new Version(0, 4, 0), registry, new MerdServiceProvider(), settings,
            (exception, _) => errors.Add(exception))
        .GetAwaiter().GetResult();

static void Register(
    MerdPluginRegistry registry,
    string id,
    IMerdContributionProvider provider,
    MerdPluginOrigin origin = MerdPluginOrigin.External)
    => registry.Register(
        new MerdPluginMetadata(id, id, "architecture-checks", new Version(1, 0)),
        origin,
        "test-package",
        ["commands", "menus", "toolbar", "panels", "importers", "exporters", "document-content", "editor", "file-drop"],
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
    string minimumMerdVersion = "0.4.0")
{
    var package = Path.Combine(root, folder);
    Directory.CreateDirectory(package);
    var assemblyPath = implementationType.Assembly.Location;
    var assemblyName = Path.GetFileName(assemblyPath);
    if (copyAssembly) File.Copy(assemblyPath, Path.Combine(package, assemblyName));
    File.WriteAllText(Path.Combine(package, "plugin.json"), JsonSerializer.Serialize(new
    {
        manifestVersion = 1, id, name = id, author = "architecture-checks", version = "1.0.0",
        minimumMerdVersion, origin = "external",
        entryPoint = new { assembly = assemblyName, type = entryType ?? implementationType.FullName },
        capabilities = typeof(IMerdPluginLifecycle).IsAssignableFrom(implementationType)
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

static T RoundTrip<T>(T value)
{
    var json = JsonSerializer.Serialize(value, JsonOptions());
    return JsonSerializer.Deserialize<T>(json, JsonOptions())
        ?? throw new InvalidOperationException("Round-trip returned null.");
}

static JsonSerializerOptions JsonOptions()
    => new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 128 };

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

sealed class InvalidDocumentImporter : IDocumentImporter
{
    public IReadOnlyCollection<string> SupportedExtensions { get; } = [".fixture"];

    public Task<MerdProject> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var project = MerdProject.CreateNew("Invalid");
        project.Document.FindFirstPage()!.Page!.Settings.WidthMm = double.NaN;
        return Task.FromResult(project);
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

sealed class MutatingFailingRepository : IProjectRepository
{
    public Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
    {
        project.Document.Title = "Mutated snapshot";
        project.Assets.Clear();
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
        project.Document.Title = "Mutated snapshot";
        foreach (var asset in project.Assets.Values)
        {
            if (asset.Data.Length != 0) asset.Data[0] = byte.MaxValue;
        }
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
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged { add { } remove { } }
    public event EventHandler<MerdEditorPluginMessageEventArgs>? MessageReceived { add { } remove { } }

    public void ShowPage(PageContent page, MerdProject project) => LastPageId = page.Id;
    public void Clear() => LastPageId = null;
    public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public void Focus() { }
    public void InsertContent(
        JsonObject node,
        JsonObject? assets = null,
        MerdEditorInsertionPlacement placement = MerdEditorInsertionPlacement.Selection) { }
    public void ExecuteCommand(string command, object? argument = null) { }
    public void SetZoom(double zoomFactor) { }
    public void Send(string pluginId, string messageType, JsonNode? payload = null) { }
}

sealed class TestAppPaths(string root) : IAppPaths
{
    public string LogsDirectory => Path.Combine(root, "logs");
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
        => registry.AddCommand(new MerdCommandContribution(id, id, (_, _) => ValueTask.CompletedTask, Order: order));
}

sealed class ThrowingContributionProvider : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution("failing.command", "Fail", (_, _) => ValueTask.CompletedTask));
        throw new InvalidOperationException("Expected registration failure.");
    }
}

sealed class OrderedProvider : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution("command.b", "B", (_, _) => ValueTask.CompletedTask, Order: 20));
        registry.AddCommand(new MerdCommandContribution("command.a", "A", (_, _) => ValueTask.CompletedTask, Order: 10));
    }
}

sealed class EditorNodeProvider(string typeId, string editorNodeType) : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            $"test.{typeId}", typeId, 1, editorNodeType,
            block => new JsonObject { ["type"] = editorNodeType, ["attrs"] = block.Data.DeepClone() },
            node => new PluginBlock { TypeId = typeId, Data = node.DeepClone().AsObject() }));
}

sealed class FileDropProvider(string id, string extension) : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddFileDropHandler(new MerdFileDropContribution(
            id, [extension], (_, _, _) => ValueTask.CompletedTask));
}

sealed class MigrationProvider : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "test.migration.block", "block", 2, MinimumReadableSchemaVersion: 1,
            Migrate: (_, _) => throw new InvalidDataException("Expected migration failure.")));
}

sealed class NativeProjectionProvider : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "test.projection.math", "math", 1,
            ProjectNativeBlock: block => block is MathBlock math
                ? new PluginBlock { Data = new JsonObject { ["latex"] = math.Latex } }
                : null,
            MaterializeNativeBlock: block => new MathBlock { Latex = block.Data["latex"]?.GetValue<string>() ?? string.Empty }));
        registry.AddInlineContent(new MerdInlineContentContribution(
            "test.projection.inline", "inline-math", 1,
            ProjectNativeContent: run => run.IsMath
                ? new PluginInlineContent { Data = new JsonObject { ["latex"] = run.MathLatex } }
                : null,
            MaterializeNativeContent: content => new InlineRun { MathLatex = content.Data["latex"]?.GetValue<string>() }));
    }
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

static class TestCapabilities
{
    public static readonly string[] Commands = ["commands"];
    public static readonly string[] Lifecycle = ["commands", "lifecycle"];
}
