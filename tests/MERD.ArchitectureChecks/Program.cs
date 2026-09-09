using System.IO.Compression;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Domain.Validation;
using MERD.Editor.Contracts;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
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
using MERD.Plugin.UI.Contracts;
using MERD.TestPlugin;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace MERD.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests : IDisposable
{
    private static readonly string[] NativeBlockTypeNames =
        ["MathBlock", "ImageBlock", "DrawingBlock", "DefinitionBlock"];
    private static PluginPayload Payload(JsonObject value) => PluginPayload.FromJsonObject(value);
    private static PluginAssemblySharingPolicy ContractAssemblySharingPolicy()
        => PluginAssemblySharingPolicy.CreateForSharedAssemblyClosure(
            typeof(IPluginContributionProvider).Assembly,
            typeof(IPluginUiContributionProvider).Assembly);
    private static PluginLoader CreatePluginLoader(PluginLifecycleOptions? lifecycleOptions = null)
        => new(ContractAssemblySharingPolicy(), lifecycleOptions: lifecycleOptions);

    public void Dispose() => TestDirectories.Cleanup();

    static void CheckExplicitOrigin()
    {
        var registry = new PluginRegistry();
        Register(registry, "test.origin", new EmptyProvider(), PluginOrigin.Native);
        Assert(registry.Plugins.Single().Origin == PluginOrigin.Native,
            "Origin must come from discovery, not author or folder naming.");
    }

    static void CheckDomainConstructionBoundary()
    {
        var domainAssembly = typeof(DocumentProject).Assembly;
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

        Assert(typeof(ProjectDocument).GetProperty("FormatVersion") is null,
            "Persistence format versions must not leak into the Domain model.");
    }

    static void CheckRegistryIsolation()
    {
        var registry = new PluginRegistry();
        Register(registry, "test.first", new CommandProvider("duplicate.command", 10));
        AssertThrows<InvalidOperationException>(
            () => Register(registry, "test.second", new CommandProvider("duplicate.command", 20)),
            "Duplicate contributions must fail.");
        Assert(registry.Commands.Count == 1, "A failed registration changed prior contributions.");

        var failing = new PluginRegistry();
        AssertThrows<InvalidOperationException>(
            () => Register(failing, "test.failing", new ThrowingContributionProvider()),
            "A throwing contribution provider must fail.");
        Assert(failing.Commands.Count == 0 && failing.Plugins.Single().State == PluginState.Failed,
            "Failed contributions were not rolled back.");
    }

    static async Task CheckSelectionRevisionIndependence()
    {
        var first = DocumentNode.PageNode("First");
        var second = DocumentNode.PageNode("Second");
        var session = new DocumentSession(new FixedClock(DateTimeOffset.UtcNow));
        await session.LoadDocumentAsync(new DocumentProject
        {
            Document = new ProjectDocument { Nodes = [first, second] }
        }, path: null, isDirty: false);
        var revision = session.ChangeVersion;
        var index = session.Index;

        var selected = await session.SelectPageAsync(second.Id);

        Assert(selected.Succeeded && session.CurrentPageNodeId == second.Id,
            "A page present in the current document could not be selected.");
        Assert(session.ChangeVersion == revision && ReferenceEquals(session.Index, index) && !session.IsDirty,
            "UI page selection changed the document revision, index or dirty state.");
        Assert(typeof(SelectPluginPageRequest).GetProperty("ExpectedRevision") is null,
            "Navigation requests must not carry a stale document revision precondition.");
    }

    static void CheckRegistryValidation()
    {
        var declarations = new PluginRegistry();
        AssertThrows<InvalidOperationException>(
            () => declarations.Register(
                new PluginMetadata("test.undeclared", "test.undeclared", "architecture-checks", new Version(1, 0)),
                PluginOrigin.External,
                "test-package",
                ["menus"],
                new CommandProvider("undeclared.command", 1)),
            "A plug-in must not provide a capability omitted from its manifest.");

        var ordered = new PluginRegistry();
        Register(ordered, "test.order", new OrderedProvider());
        ordered.Seal();
        Assert(ordered.Commands.Select(item => item.Contribution.Id).SequenceEqual(["command.a", "command.b"]),
            "Contribution ordering is not deterministic.");

        var collisions = new PluginRegistry();
        Register(collisions, "test.node.one", new EditorNodeProvider("node.one", "sameNode"));
        AssertThrows<InvalidOperationException>(
            () => Register(collisions, "test.node.two", new EditorNodeProvider("node.two", "sameNode")),
            "Duplicate editor node types must fail.");

        var reserved = new PluginRegistry();
        AssertThrows<InvalidOperationException>(
            () => Register(reserved, "test.reserved", new EditorNodeProvider("reserved", "paragraph")),
            "Plug-ins must not replace structural editor nodes.");

        var fileDrops = new PluginRegistry();
        Register(fileDrops, "test.drop.one", new FileDropProvider("drop.one", ".fixture"));
        AssertThrows<InvalidOperationException>(
            () => Register(fileDrops, "test.drop.two", new FileDropProvider("drop.two", ".FIXTURE")),
            "Two plug-ins must not claim the same dropped-file extension.");
    }

    static void CheckHostPluginIsolation()
    {
        var root = FindRepositoryRoot();
        var forbidden = new[]
        {
            "MERD.Plugin.Dictionary",
            "MERD.Plugin.Navigation",
            "MERD.Plugin.Lectern",
            "MERD.Plugin.Formats",
            "MERD.Plugin.Hyperlinks",
            "antoniodim.merd.hyperlinks"
        };
        var hostRoots = new[]
        {
            Path.Combine(root, "src", "MERD.Avalonia"),
            Path.Combine(root, "src", "MERD.Avalonia.PluginAdapters"),
            Path.Combine(root, "src", "MERD.Extensibility"),
            Path.Combine(root, "src", "MERD.ImportExport")
        };
        foreach (var hostRoot in hostRoots)
        {
            foreach (var file in Directory.EnumerateFiles(hostRoot, "*.*", SearchOption.AllDirectories)
                         .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                             || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
            {
                var text = File.ReadAllText(file);
                Assert(!forbidden.Any(text.Contains),
                    $"Host project '{Path.GetRelativePath(root, file)}' references a concrete plug-in.");
            }
        }
        Assert(!File.Exists(Path.Combine(root, "src", "MERD.Avalonia", "Composition", "NativePluginFormatAdapters.cs")),
            "Native format adapters still exist in the host.");
        Assert(!File.Exists(Path.Combine(root, "src", "MERD.Plugins", "MERD.Plugin.Formats", "plugin.json")),
            "The retired built-in Formats plug-in is still packaged.");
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
            RecoveryRepresentation = new PluginRecoveryRepresentation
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
        var project = new DocumentProject
        {
            Document = new ProjectDocument { Nodes = [page] }
        };
        var repository = new ProjectPackageRepository();
        repository.SaveAsync(path, project).GetAwaiter().GetResult();
        var restoredPage = repository.LoadAsync(path).GetAwaiter().GetResult().Document.FindFirstPage()!.Page!;
        var restored = restoredPage.Blocks.OfType<PluginBlock>().Single();
        var restoredInline = restoredPage.Blocks.OfType<ParagraphBlock>().Single().Runs.Single();

        Assert(JsonNode.DeepEquals(block.Data.ToJsonObject(), restored.Data.ToJsonObject()),
            "Opaque block data changed.");
        Assert(restored.ExtensionData?.ContainsKey("futureMetadata") == true
            && restored.RecoveryRepresentation?.ExtensionData?.ContainsKey("futureFallback") == true,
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
        var project = new DocumentProject { Document = new ProjectDocument { Nodes = [page] } };
        var registry = new PluginRegistry();
        Register(registry, "test.migration", new MigrationProvider());
        registry.Seal();
        PluginContentMigration.Apply(project, registry);
        Assert(plugin.SchemaVersion == 1 && plugin.Data["preserve"]?.GetValue<int>() == 42,
            "Failed migration changed opaque data.");
    }

    static void CheckPluginContentContractBoundary()
    {
        var names = typeof(ProjectDocumentBlockContribution).GetProperties()
            .Concat(typeof(HostInlineContentContribution).GetProperties())
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert(!names.Any(name => name.Contains("Native", StringComparison.Ordinal)),
            "Plug-in content contracts still expose native Domain compatibility adapters.");
        var domain = typeof(DocumentBlock).Assembly;
        Assert(NativeBlockTypeNames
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
        var document = new ProjectDocument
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
            await using (var discoveryLoader = CreatePluginLoader())
            using (var discovery = await LoadAsync(discoveryLoader, root, new PluginRegistry(), store, errors))
            {
                Assert(discovery.Entries.Single().State == PluginState.Disabled,
                    "An untrusted external package activated by default.");
                await discovery.SetEnabledAsync("test.external", true);
            }

            errors.Clear();
            var registry = new PluginRegistry();
            await using var loader = CreatePluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(errors.Count == 0 && catalog.Entries.Single().State == PluginState.Active,
                errors.FirstOrDefault()?.ToString() ?? "Explicitly trusted external package did not activate.");
            registry.Seal();
            Assert(registry.TryGetCommand("test.fixture.command", out _), "External contribution is missing.");

            File.AppendAllText(Path.Combine(root, "valid", "plugin.json"), Environment.NewLine);
            await using var changedLoader = CreatePluginLoader();
            using var changed = await LoadAsync(changedLoader, root, new PluginRegistry(), store, []);
            Assert(changed.Entries.Single().State == PluginState.Disabled,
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
            await using (var discoveryLoader = CreatePluginLoader())
            using (var discovery = await LoadAsync(discoveryLoader, root, new PluginRegistry(), store, errors))
            {
                await discovery.SetEnabledAsync("test.missing-assembly", true);
                await discovery.SetEnabledAsync("test.missing-entry", true);
            }
            var registry = new PluginRegistry();
            await using var loader = CreatePluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(errors.Count >= 4, "Invalid packages were not all logged.");
            Assert(catalog.Entries.Count == 2 && catalog.Entries.All(item => item.State == PluginState.Failed),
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
            WriteTestPluginPackage(root, "e-sdk-3", "test.sdk-3", typeof(ValidTestPlugin), sdkMajorVersion: 3);
            var store = new MemoryPluginSettingsStore(new PluginSettings
            {
                Enabled = new Dictionary<string, bool>(StringComparer.Ordinal) { ["test.disabled"] = false }
            });
            var registry = new PluginRegistry();
            var errors = new List<Exception>();
            await using var loader = CreatePluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.incompatible").State == PluginState.Incompatible,
                "Incompatible plug-in was not isolated.");
            Assert(catalog.Entries.Single(item => item.Metadata.Id == "test.disabled").State == PluginState.Disabled,
                "Disabled plug-in was activated.");
            Assert(catalog.Entries.Count(item => item.Metadata.Id == "test.duplicate") == 1 && errors.Count >= 2,
                "Duplicate identifier was not rejected and logged.");
            Assert(errors.Any(error => error.ToString().Contains("targets SDK major 3", StringComparison.Ordinal)),
                "An SDK 3 package was not rejected with an explicit compatibility diagnostic.");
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
            await using (var discoveryLoader = CreatePluginLoader())
            using (var discovery = await LoadAsync(discoveryLoader, root, new PluginRegistry(), store, errors))
            {
                await discovery.SetEnabledAsync("test.lifecycle", true);
            }
            errors.Clear();
            var registry = new PluginRegistry();
            await using var loader = CreatePluginLoader();
            using var catalog = await LoadAsync(loader, root, registry, store, errors);
            Assert(catalog.Entries.Single().State == PluginState.Failed && registry.Commands.Count == 0,
                "Initialization failure did not roll back contributions.");
            Assert(errors.Count == 1, "Initialization failure was not logged exactly once.");
            registry.Seal();
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static async Task CheckPluginInitializationTimeout()
    {
        var root = CreateTemporaryDirectory("merd-plugin-init-timeout");
        try
        {
            WriteTestPluginPackage(
                root,
                "a-hanging",
                "test.lifecycle-timeout-a",
                typeof(HangingLifecyclePlugin),
                origin: "native");
            WriteTestPluginPackage(
                root,
                "b-hanging",
                "test.lifecycle-timeout-b",
                typeof(HangingLifecyclePlugin),
                origin: "native");
            var tracker = new TrackingPluginCapabilities();
            var errors = new List<Exception>();
            var registry = new PluginRegistry();
            var stopwatch = Stopwatch.StartNew();
            await using var loader = CreatePluginLoader(
                new PluginLifecycleOptions(
                    TimeSpan.FromMilliseconds(80),
                    TimeSpan.FromMilliseconds(120)));
            using var catalog = await loader.LoadAsync(
                [new PluginSource(root, PluginOrigin.Native)],
                new Version(0, 4, 0),
                registry,
                new MemoryPluginSettingsStore(),
                (exception, _) => errors.Add(exception),
                id => new PluginContext(
                    id, tracker, tracker, tracker, tracker, tracker, tracker, tracker, CancellationToken.None));

            Assert(stopwatch.Elapsed < TimeSpan.FromSeconds(2), "A hanging plug-in blocked discovery beyond its budget.");
            Assert(catalog.Entries.Count == 2
                   && catalog.Entries.All(entry => entry.State == PluginState.Failed)
                   && registry.Commands.Count == 0,
                "A timed-out plug-in remained active or retained contributions.");
            Assert(errors.Count == 2 && errors.All(HasInnerException<TimeoutException>),
                "A plug-in initialization timeout was not reported distinctly.");
            Assert(tracker.DisposeCount == 2, "Timed-out plug-in contexts were not disposed exactly once.");
        }
        finally { DeletePluginTestDirectory(root); }
    }

    static bool HasInnerException<T>(Exception exception) where T : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is T) return true;
        }
        return false;
    }

    static async Task CheckPluginContextDisposal()
    {
        var root = CreateTemporaryDirectory("merd-plugin-context-disposal");
        try
        {
            WriteTestPluginPackage(root, "sdk", "test.sdk-context", typeof(SdkTestPlugin), origin: "native");
            var tracker = new TrackingPluginCapabilities();
            var loader = CreatePluginLoader();
            using var catalog = await loader.LoadAsync(
                [new PluginSource(root, PluginOrigin.Native)],
                new Version(0, 4, 0), new PluginRegistry(),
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
            await using var loader = CreatePluginLoader();
            using var catalog = await loader.LoadAsync(
                    [
                        new PluginSource(missing, PluginOrigin.External, true),
                    new PluginSource(invalidDirectory, PluginOrigin.External, true)
                    ],
                    new Version(0, 4, 0),
                    new PluginRegistry(),
                    new MemoryPluginSettingsStore(new PluginSettings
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
        Assert(LecternStateCodec.Validate(new PluginStateValue(encoded, [assetId])).IsValid,
            "A valid Lectern asset binding was rejected.");
        Assert(!LecternStateCodec.Validate(new PluginStateValue(encoded, [])).IsValid,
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
                || reference.Name is "MERD.Plugin.SDK" or "MERD.Kernel" or "MERD.ImportExport.Contracts"),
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
                RecoveryRepresentation = new PluginRecoveryRepresentation { Label = "Diagram", PlainText = "A -> B" }
            }
            ]);
            var project = new DocumentProject
            {
                Document = new ProjectDocument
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
            var repository = new ProjectPackageRepository();
            repository.SaveAsync(path, project).GetAwaiter().GetResult();
            var firstLength = new FileInfo(path).Length;
            Assert(AppendOnlyProjectContainer.LooksLikeV12(path), "The writer did not produce a v12 container.");
            var loaded = repository.LoadAsync(path).GetAwaiter().GetResult();
            Assert(JsonNode.DeepEquals(opaque, loaded.Document.FindFirstPage()!.Page!.Blocks.OfType<PluginBlock>().Single().Data.ToJsonObject())
                && JsonNode.DeepEquals(opaque, loaded.Document.PluginStates.Single().Data.ToJsonObject()),
                "Unknown plug-in data changed after package load.");
            Assert(loaded.Assets.Count == 2
                && ReadAssetBytes(loaded.Assets[firstAsset.Id]).AsSpan().SequenceEqual(sharedBytes)
                && ReadAssetBytes(loaded.Assets[secondAsset.Id]).AsSpan().SequenceEqual(sharedBytes),
                "Content-addressed assets did not preserve their logical identifiers.");
            Assert(loaded.Assets.Values.All(asset => asset.Content.TryGetMemory() is null),
                "Loading a package eagerly materialized its v12 assets.");
            repository.SaveAsync(path, loaded).GetAwaiter().GetResult();
            Assert(new FileInfo(path).Length > firstLength,
                "Saving an unchanged package did not append a new commit index.");
            var reopened = repository.LoadAsync(path).GetAwaiter().GetResult();
            Assert(JsonNode.DeepEquals(opaque, reopened.Document.PluginStates.Single().Data.ToJsonObject()),
                "Unknown plug-in state changed after package re-save.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckPackageWriterLimits()
    {
        var root = CreateTemporaryDirectory("merd-package-limits");
        try
        {
            var project = DocumentProject.CreateNew("Limits");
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
                () => new ProjectPackageRepository().SaveAsync(Path.Combine(root, "too-many.merd"), project).GetAwaiter().GetResult(),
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
            var repository = new ProjectPackageRepository();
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

                }
            }
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckAtomicPackageReplacement()
    {
        var root = CreateTemporaryDirectory("merd-atomic-replacement");
        var path = Path.Combine(root, "compacted.merd");
        try
        {
            var project = DocumentProject.CreateNew("Compaction");
            project = project with
            {
                Document = project.Document with
                {
                    Settings = project.Document.Settings with { CreateBackupOnSave = false }
                }
            };
            var repository = new ProjectPackageRepository();
            repository.SaveAsync(path, project).GetAwaiter().GetResult();
            repository.SaveAsync(path, project).GetAwaiter().GetResult();
            repository.SaveAsync(path, project).GetAwaiter().GetResult();

            Assert(AppendOnlyProjectContainer.LooksLikeV12(path),
                "Append-only publication did not retain a valid v12 container.");
            var reopened = repository.LoadAsync(path).GetAwaiter().GetResult();
            Assert(reopened.Document.Id == project.Document.Id
                   && reopened.Document.Title == project.Document.Title,
                "Atomic package replacement changed the logical document.");
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task CheckFuzzedPackages()
    {
        var root = CreateTemporaryDirectory("merd-fuzzed-packages");
        try
        {
            var random = new Random(20260811);
            var repository = new ProjectPackageRepository();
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


                }
            }
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckDomainNumericValidation()
    {
        var project = DocumentProject.CreateNew("Numeric validation");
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

    static async Task CheckDocumentCommandBoundary()
    {
        var session = new DocumentSession();
        var version = session.ChangeVersion;
        var result = await session.ExecuteAsync(new AddPageCommand());
        Assert(result.Succeeded && result.Value is not null,
            "A valid document command did not execute.");
        Assert(session.IsDirty && session.ChangeVersion > version,
            "A document command did not update session state.");
        Assert(session.Index.TryGetNode(result.Value!.Id, out var indexed)
               && ReferenceEquals(indexed, result.Value),
            "The document index did not contain the command-created node.");
    }

    static async Task CheckEquivalentPageSnapshotDoesNotDirtySession()
    {
        var session = new DocumentSession();
        var page = session.Snapshot.Document.FindFirstPage()!;
        var revision = session.ChangeVersion;

        var result = await session.ExecuteAsync(new ReplacePageContentCommand(page.Page!.Id, page.Page), revision);

        Assert(result.Succeeded
               && session.ChangeVersion == revision
               && !session.IsDirty,
            "Applying an unchanged editor snapshot incorrectly marked the document dirty.");
    }

    static void CheckEquivalentTiptapRoundTripKeepsPageInstance()
    {
        var page = new PageContent();
        var mapper = new TiptapDocumentMapper(new PluginRegistry());
        var roundTrip = mapper.ApplyTiptapDocument(mapper.ToTiptapDocument(page), page);

        Assert(ReferenceEquals(roundTrip, page),
            "An unchanged Tiptap round-trip created a replacement page content instance.");
    }

    static async Task CheckFailedDocumentCommandRollback()
    {
        var session = new DocumentSession();
        var title = session.Snapshot.Title;
        var revision = session.ChangeVersion;
        var result = await session.ExecuteAsync(new MutateThenFailCommand());

        Assert(!result.Succeeded, "A failing document command reported success.");
        Assert(session.Snapshot.Title == title
            && session.ChangeVersion == revision
            && !session.IsDirty,
            "A failing document command leaked a partial mutation into the active session.");
    }

    static async Task CheckDocumentRevisionConflict()
    {
        var session = new DocumentSession();
        var staleRevision = session.ChangeVersion;
        Assert((await session.ExecuteAsync(new AddPageCommand())).Succeeded,
            "The setup command for the revision conflict test failed.");
        var snapshot = session.Snapshot;
        var result = await session.ExecuteAsync(new AddPageCommand(), staleRevision);

        Assert(!result.Succeeded
               && session.ChangeVersion == snapshot.Revision
               && session.Index.Revision == snapshot.Revision,
            "A stale command changed the document or its revisioned index.");
    }

    static async Task CheckRevisionAwareDocumentIndex()
    {
        var first = DocumentNode.PageNode("First");
        var second = DocumentNode.PageNode("Second");
        var project = DocumentProject.CreateNew("Indexed") with
        {
            Document = DocumentProject.CreateNew("Indexed").Document with { Nodes = [first, second] }
        };
        var session = new DocumentSession();
        await session.LoadDocumentAsync(project, null, false);
        session.Index.TryGetNode(second.Id, out var indexedSecondBefore);
        var revision = session.ChangeVersion;

        var updatedPage = first.Page! with { Blocks = [ParagraphBlock.FromText("Changed")] };
        var result = await session.ExecuteAsync(new ReplacePageContentCommand(first.Page.Id, updatedPage), revision);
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
            "DocumentSnapshot exposes the complete DocumentProject aggregate.");
        Assert(!typeof(DocumentSession).GetMethods().Any(method => method.IsPublic
            && (method.ReturnType == typeof(DocumentProject)
                || method.GetParameters().Any(parameter => parameter.ParameterType == typeof(DocumentProject))
                    && !string.Equals(method.Name, nameof(DocumentSession.LoadDocumentAsync), StringComparison.Ordinal))),
            "DocumentSession publicly exposes the live DocumentProject outside the explicit load boundary.");
        Assert(snapshot.Assets.Count == 0, "A document snapshot exposed mutable asset state.");
    }

    static void CheckPluginIdentifierPolicy()
    {
        Assert(ExternalIdentifierPolicy.IsValid("com.example.plugin"),
            "A normal plug-in identifier was rejected.");
        Assert(!ExternalIdentifierPolicy.IsValid("invalid:plugin"),
            "The identifier policy accepted a Windows-incompatible plug-in ID.");
        AssertThrows<InvalidDataException>(
            () => new PluginMetadata("invalid:plugin", "Invalid", "Tests", new Version(1, 0)).Validate(),
            "Invalid plug-in metadata was accepted.");
    }

    static void CheckPluginQuarantineRoundTrip()
    {
        var document = ProjectDocument.CreateNew("Quarantine") with
        {
            PluginQuarantine = [new PluginQuarantineEntry
            {
            Scope = PluginQuarantineScope.DocumentState,
            PluginId = "com.example.plugin",
            TypeId = "state",
            SchemaVersion = 2,
            Reason = "invalid state",
            Data = Payload(new JsonObject { ["preserve"] = true })
            }]
        };
        var restored = DocumentSnapshot.Create(new DocumentProject { Document = document }).Document;
        Assert(restored.PluginQuarantine.Length == 1
               && restored.PluginQuarantine[0].Data["preserve"]?.GetValue<bool>() == true,
            "Quarantined plug-in data was not preserved by persistence.");
    }

    static async Task CheckImportValidation()
    {
        var session = new DocumentSession();
        var original = session.Snapshot;
        var coordinator = new ImportExportCoordinator(
            [new InvalidDocumentImporter()], [], session, new AtomicDocumentExportPublisher());
        var result = await coordinator.ImportAsync("invalid.fixture");
        Assert(!result.Succeeded
            && session.ChangeVersion == original.Revision
            && session.Snapshot.DocumentId == original.DocumentId,
            "An invalid imported aggregate replaced the active document session.");
    }

    static async Task CheckAssetPreparation()
    {
        var session = new DocumentSession();
        var service = new AssetService(
            session,
            new FixedAssetFileReader(new AssetFileContent("sample.pdf", "application/pdf", [1, 2, 3])));
        var prepared = await service.PrepareFileAsync("sample.pdf");
        Assert(session.Snapshot.Assets.Count == 0 && !session.IsDirty,
            "Preparing an asset changed the active document before the caller committed it.");

        await service.CommitPreparedAsync(prepared);
        Assert(session.Snapshot.Assets.ContainsKey(prepared.Id) && session.IsDirty,
            "Committing a prepared asset did not update the document session.");

        var tampered = ProjectAsset.Create(prepared.Id, "tampered.pdf", "application/pdf", [9]);
        await Xunit.Assert.ThrowsAsync<InvalidDataException>(() => service.CommitPreparedAsync(tampered));
    }

    static async Task CheckPageScopedAssets()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var first = WithBlocks(DocumentNode.PageNode("First"), PluginImage(firstId));
        var second = WithBlocks(DocumentNode.PageNode("Second"), PluginImage(secondId));
        var scoped = DocumentAssetReferences.Collect(first.Page!);
        Assert(scoped.SetEquals([firstId]) && !scoped.Contains(secondId),
            "A page asset inventory included assets belonging only to another page.");

        var project = DocumentProject.CreateNew("Assets") with
        {
            Document = DocumentProject.CreateNew("Assets").Document with { Nodes = [first, second] },
            Assets = System.Collections.Immutable.ImmutableDictionary<Guid, ProjectAsset>.Empty
                .Add(firstId, ProjectAsset.Create(firstId, "first.png", "image/png", [1]))
                .Add(secondId, ProjectAsset.Create(secondId, "second.png", "image/png", [2]))
        };
        var session = new DocumentSession();
        await session.LoadDocumentAsync(project, null, false);
        Assert(await new DocumentStructureService(session).DeleteAsync(first)
               && !session.Snapshot.Assets.ContainsKey(firstId)
               && session.Snapshot.Assets.ContainsKey(secondId)
               && project.Assets.ContainsKey(firstId),
            "Deleting a page retained its orphaned asset in the live session.");
    }

    static async Task CheckDocumentRecoveryLifecycle()
    {
        var root = CreateTemporaryDirectory("merd-recovery");
        try
        {
            var paths = new TestAppPaths(root);
            var recovery = new DocumentRecoveryService(new ProjectPackageRepository(), paths);
            var project = DocumentProject.CreateNew("Recoverable");
            await recovery.SaveAsync(project);
            await recovery.SaveAsync(project);
            var snapshot = await recovery.GetLatestAsync();
            Assert(snapshot?.Project.Document.Title == "Recoverable"
                && Directory.EnumerateFiles(paths.RecoveryDirectory, "*.bak").Any() == false,
                "Recovery did not round-trip or created normal-save backups.");
            await recovery.DeleteAsync(project.Document.Id);
            Assert(!Directory.EnumerateFiles(paths.RecoveryDirectory).Any(),
                "Recovery files were not removed after completion.");
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task CheckFailedSavePreservesSession()
    {
        var session = new DocumentSession();
        var assetId = Guid.NewGuid();
        var originalModifiedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var project = DocumentProject.CreateNew("Original");
        project = project with
        {
            Document = project.Document with { ModifiedUtc = originalModifiedUtc },
            Assets = project.Assets.Add(assetId, ProjectAsset.Create(
                assetId, "unused.bin", "application/octet-stream", [1, 2, 3]))
        };
        await session.LoadDocumentAsync(project, path: null, isDirty: true);

        var service = new DocumentService(
            session,
            new MutatingFailingRepository(),
            new FixedClock(originalModifiedUtc.AddDays(1)));
        var result = await service.SaveAsync("failed.merd");

        Assert(!result.Succeeded
            && session.IsDirty
            && session.CurrentPath is null
            && session.Snapshot.Title == "Original"
            && session.Snapshot.ModifiedUtc == originalModifiedUtc
            && session.Snapshot.Assets.ContainsKey(assetId),
            "A failed save changed the active document session.");
    }

    static async Task CheckConcurrentEditDuringSave()
    {
        var session = new DocumentSession();
        await session.LoadDocumentAsync(DocumentProject.CreateNew("Concurrent"), path: null, isDirty: true);
        var repository = new CallbackRepository(async () => { _ = await session.ExecuteAsync(new AddPageCommand()); });
        var service = new DocumentService(session, repository, new FixedClock(DateTimeOffset.UtcNow));

        var result = await service.SaveAsync("concurrent.merd");
        Assert(result.Succeeded && session.IsDirty && session.CurrentPath == "concurrent.merd",
            "An edit made during persistence was incorrectly marked as saved.");
    }

    static async Task CheckLatestNavigationWins()
    {
        var project = DocumentProject.CreateNew("Navigation");
        var first = project.Document.FindFirstPage()!;
        var second = DocumentNode.PageNode("Second");
        project = project with { Document = project.Document with { Nodes = project.Document.Nodes.Add(second) } };
        var session = new DocumentSession();
        await session.LoadDocumentAsync(project, path: null, isDirty: false);
        var editor = new RecordingEditorGateway
        {
            SynchronizationState = EditorSynchronizationState.Pending
        };
        var state = new BlockingStateCoordinator();
        using var navigator = new WorkspaceNavigator(session, editor, state);

        var firstNavigation = navigator.NavigateAsync(first.Id);
        await state.FirstFlushStarted.Task;
        var secondNavigation = navigator.NavigateAsync(second.Id);
        state.ReleaseFirstFlush();
        await Task.WhenAll(firstNavigation, secondNavigation);

        Assert(navigator.SelectedNodeId == second.Id && editor.LastPageId == second.Page!.Id,
            "A newer navigation request was dropped while an earlier page was flushing.");
    }

    static async Task CheckStructuralDeletionInvalidatesEditorPage()
    {
        var project = DocumentProject.CreateNew("Delete");
        var first = project.Document.FindFirstPage()!;
        var second = DocumentNode.PageNode("Second");
        project = project with { Document = project.Document with { Nodes = project.Document.Nodes.Add(second) } };
        var session = new DocumentSession();
        await session.LoadDocumentAsync(project, path: null, isDirty: false);
        var editor = new RecordingEditorGateway();
        using var navigator = new WorkspaceNavigator(session, editor, new ImmediateStateCoordinator());

        await navigator.NavigateAsync(first.Id);
        Assert(editor.LastPageId == first.Page!.Id, "The initial page was not shown in the editor.");
        Assert(await new DocumentStructureService(session).DeleteAsync(first), "The selected page could not be deleted.");
        Assert(session.CurrentPageNodeId == second.Id,
            "Deleting the selected page left the document session pointing to a removed page.");
        Assert(navigator.SelectedNodeId is null && editor.LastPageId is null,
            "Deleting the selected page left a stale page selected in the editor.");

        await navigator.NavigateAsync(second.Id);
        Assert(editor.LastPageId == second.Page!.Id,
            "The editor could not navigate after the selected page was deleted.");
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
            session,
            new AtomicDocumentExportPublisher());
        AssertThrows<OperationCanceledException>(
            () => coordinator.ImportAsync("cancelled.fixture", cancellation.Token).GetAwaiter().GetResult(),
            "Import converted cancellation into an ordinary failure.");
        AssertThrows<OperationCanceledException>(
            () => coordinator.ExportAsync("cancelled.mutating", cancellation.Token).GetAwaiter().GetResult(),
            "Export converted cancellation into an ordinary failure.");
    }

    static async Task CheckExportSnapshotIsolation()
    {
        var root = CreateTemporaryDirectory("merd-export-snapshot");
        try
        {
            var session = new DocumentSession();
            var assetId = Guid.NewGuid();
            var project = DocumentProject.CreateNew("Original");
            project = project with
            {
                Assets = project.Assets.Add(assetId, ProjectAsset.Create(
                    assetId, "original.bin", "application/octet-stream", [1, 2, 3]))
            };
            await session.LoadDocumentAsync(project, path: null, isDirty: true);
            var coordinator = new ImportExportCoordinator(
                [], [new MutatingExporter()], session, new AtomicDocumentExportPublisher());
            var result = await coordinator.ExportAsync(Path.Combine(root, "document.mutating"));
            Assert(result.Succeeded
                && session.Snapshot.Title == "Original"
                && ReadAssetBytes(session.Snapshot.Assets[assetId]).AsSpan().SequenceEqual(new byte[] { 1, 2, 3 }),
                "An exporter changed the active document session.");
        }
        finally { Directory.Delete(root, true); }
    }

    static void CheckEditorLoadPayloadExcludesAssets()
    {
        var registry = new PluginRegistry();
        Register(registry, "test.transfer", new EditorNodeProvider("transfer", "transferNode"));
        var mapper = new TiptapDocumentMapper(registry);
        var assetId = Guid.NewGuid();
        var project = DocumentProject.CreateNew("Transfer");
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
        var mapper = new TiptapDocumentMapper(new PluginRegistry());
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
        var mapper = new TiptapDocumentMapper(new PluginRegistry());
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
        var schema = File.ReadAllText(Path.Combine(root, "src", "MERD.Editor.Tiptap", "src", "editor-schema.ts"));
        Assert(editor.Contains("listItem: false", StringComparison.Ordinal)
            && schema.Contains("content: 'paragraph'", StringComparison.Ordinal),
            "The editor still allows block content inside MERD list items.");

        var router = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Editor", "EditorMessageRouter.cs"));
        var operations = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Avalonia", "Editor", "EditorOperationRegistry.cs"));
        Assert(router.Contains("FailSnapshot(payload, exception)", StringComparison.Ordinal)
            && router.Contains("_operations.FailSnapshot", StringComparison.Ordinal)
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
        var mapper = new TiptapDocumentMapper(new PluginRegistry());
        var target = mapper.ApplyTiptapDocument(EditorDocument(mapper.ToNode(source)), new PageContent());
        Assert(target.Blocks.Single() is ListBlock restored
               && restored.Items.Single().Id == itemId,
            "A list item identifier changed during the editor round-trip.");
    }

    static void CheckEditorInlineIdentifiers()
    {
        var mapper = new TiptapDocumentMapper(new PluginRegistry());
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
        var registry = new PluginRegistry();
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
        var project = DocumentProject.CreateNew("Snapshot");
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
        var project = DocumentProject.CreateNew("References");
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
            var project = DocumentProject.CreateNew("Export");
            project = project with
            {
                Assets = project.Assets.Add(assetId, ProjectAsset.Create(
                    assetId, "image.png", "image/png", [1, 2, 3]))
            };
            project = WithFirstPageBlocks(project, PluginImage(assetId));
            var target = Path.Combine(root, "export.md");
            new AtomicDocumentExportPublisher().PublishAsync(new MarkdownExporter(), project, target).GetAwaiter().GetResult();
            var markdown = File.ReadAllText(target);
            var referencedDirectory = Directory.EnumerateDirectories(root, "export_assets.*").Single();
            Assert(markdown.Contains(Path.GetFileName(referencedDirectory) + "/", StringComparison.Ordinal)
                && Directory.EnumerateFiles(referencedDirectory).Count() == 1
                && !markdown.Contains(".tmp_assets", StringComparison.Ordinal),
                "Atomic Markdown export did not commit its sidecar asset directory consistently.");

            new AtomicDocumentExportPublisher().PublishAsync(new MarkdownExporter(), project, target).GetAwaiter().GetResult();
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
                DocumentProject.CreateNew("Portable PDF"),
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
        var bridge = File.ReadAllText(Path.Combine(root, "src", "MERD.Editor.Tiptap", "src", "editor-bridge.ts"));
        var envelope = File.ReadAllText(Path.Combine(root, "src", "MERD.Editor.Tiptap", "src", "plugin-envelope.ts"));
        var dictionary = File.ReadAllText(Path.Combine(
            root, "src", "MERD.Plugins", "MERD.Plugin.Dictionary", "bundle", "editor", "dictionary.js"));
        Assert(bridge.Contains("createPluginEnvelope(", StringComparison.Ordinal)
               && envelope.Contains("contractVersion: 1", StringComparison.Ordinal)
               && envelope.Contains("generation: context.generation", StringComparison.Ordinal)
               && dictionary.Contains("sdk.send('entryActivated'", StringComparison.Ordinal),
            "Dictionary activation is not carried by the versioned, page-scoped editor envelope.");
    }

    static void CheckMalformedSidecarExport()
    {
        var root = CreateTemporaryDirectory("merd-invalid-export-artifact");
        try
        {
            var target = Path.Combine(root, "export.txt");
            File.WriteAllText(target, "previous generation");
            AssertThrows<InvalidDataException>(
                () => new AtomicDocumentExportPublisher().PublishAsync(
                    new MalformedArtifactExporter(), DocumentProject.CreateNew(), target).GetAwaiter().GetResult(),
                "A file declared as an auxiliary directory was accepted.");
            Assert(File.ReadAllText(target) == "previous generation",
                "An invalid sidecar generation replaced the committed document.");
        }
        finally { Directory.Delete(root, true); }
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
            var repository = new ProjectPackageRepository();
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

    static CanonicalDocumentInventory CanonicalInventory(DocumentProject project)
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
        var infrastructure = typeof(ProjectPackageRepository).Assembly;
        Assert(infrastructure.GetTypes().All(type =>
                   !type.Name.Contains("RevisionStore", StringComparison.Ordinal)
                   && !type.Name.Contains("PersistenceProjectV9", StringComparison.Ordinal)
                   && type.Name != "ProjectAssetSource"),
            "Legacy v9 revision mechanics remain in Infrastructure.");
    }

    static void CheckEditorGatewayResponsibilities()
    {
        var gateway = typeof(NativeWebEditorGateway);
        var privateFieldTypes = gateway
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Select(field => field.FieldType)
            .ToHashSet();
        var abandonedAsyncMethods = gateway
            .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(method => method.ReturnType == typeof(void))
            .Where(method => method.GetCustomAttribute<AsyncStateMachineAttribute>() is not null)
            .ToArray();
        Assert(privateFieldTypes.Contains(typeof(EditorPageSession))
               && privateFieldTypes.Contains(typeof(EditorUiTaskRunner))
               && abandonedAsyncMethods.Length == 0,
            "The WebView facade still owns raw page state or abandons asynchronous operations.");
    }

    static void CheckPluginPanelLifetime()
    {
        var lifetime = new CountingDisposable();
        var panel = new PluginPanelInstance(new global::Avalonia.Controls.Border(), new object(), lifetime);
        panel.Dispose();
        panel.Dispose();
        Assert(lifetime.DisposeCount == 1, "A plug-in panel lifetime was disposed more than once.");

    }

    static void CheckProjectBoundaries()
    {
        var root = FindRepositoryRoot();
        var manifests = Directory.EnumerateFiles(Path.Combine(root, "src", "MERD.Plugins"), "plugin.json", SearchOption.AllDirectories);
        foreach (var manifestPath in manifests)
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var version = manifest.RootElement.GetProperty("version").GetString();
            Assert(Version.TryParse(version, out var parsedVersion) && parsedVersion >= new Version(0, 1, 0),
                $"Plug-in does not declare a valid independent version: {manifestPath}");
        }
    }

    static void CheckEditorPluginOwnership()
    {
        var root = FindRepositoryRoot();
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

    static Task<PluginCatalog> LoadAsync(
        PluginLoader loader,
        string root,
        PluginRegistry registry,
        IPluginSettingsStore settings,
        List<Exception> errors)
        => loader.LoadAsync(
                [new PluginSource(root, PluginOrigin.External)],
                new Version(0, 4, 0), registry, settings,
                (exception, _) => errors.Add(exception),
                pluginContextFactory: id =>
                {
                    var capabilities = new TrackingPluginCapabilities();
                    return new PluginContext(
                        id, capabilities, capabilities, capabilities, capabilities,
                        capabilities, capabilities, capabilities, CancellationToken.None);
                });

    static void Register(
        PluginRegistry registry,
        string id,
        IHostContributionProvider provider,
        PluginOrigin origin = PluginOrigin.External)
        => registry.Register(
            new PluginMetadata(id, id, "architecture-checks", new Version(1, 0)),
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
        string origin = "external",
        int sdkMajorVersion = PluginSdkContract.MajorVersion)
    {
        var package = Path.Combine(root, folder);
        Directory.CreateDirectory(package);
        var assemblyPath = implementationType.Assembly.Location;
        var assemblyName = Path.GetFileName(assemblyPath);
        if (copyAssembly) File.Copy(assemblyPath, Path.Combine(package, assemblyName));
        File.WriteAllText(Path.Combine(package, "plugin.json"), JsonSerializer.Serialize(new
        {
            manifestVersion = 1,
            sdkMajorVersion,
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
        RecoveryRepresentation = new PluginRecoveryRepresentation { Label = "Image", PreviewAssetId = assetId }
    };

    static DocumentNode WithBlocks(DocumentNode pageNode, params DocumentBlock[] blocks)
        => pageNode with { Page = pageNode.Page! with { Blocks = [.. blocks] } };

    static DocumentProject WithFirstPageBlocks(DocumentProject project, params DocumentBlock[] blocks)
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

        public DocumentCommandResult<DocumentNode> Execute(DocumentProject project)
        {
            var chapter = project.Document.Nodes.FirstOrDefault(node => node.IsContainer);
            if (chapter is null)
            {
                return DocumentCommandResult.Failure<DocumentNode>(project, "No chapter is available.");
            }
            var page = DocumentNode.PageNode("Command page");
            var index = project.Document.Nodes.IndexOf(chapter);
            var updated = chapter with { Children = chapter.Children.Add(page) };
            var candidate = project with { Document = project.Document with { Nodes = project.Document.Nodes.SetItem(index, updated) } };
            return DocumentCommandResult.Success(candidate, page);
        }

    }

    private sealed class MutateThenFailCommand : IDocumentCommand<bool>
    {
        public DocumentCommandResult<bool> Execute(DocumentProject project)
        {
            var candidate = project with { Document = project.Document with { Title = "This mutation must be discarded" } };
            return DocumentCommandResult.Failure<bool>(candidate, "Expected failure.");
        }
    }

    sealed class InvalidDocumentImporter : IDocumentImporter
    {
        public IReadOnlyCollection<string> SupportedExtensions { get; } = [".fixture"];

        public Task<DocumentProject> ImportAsync(string path, CancellationToken cancellationToken = default)
        {
            var page = DocumentNode.PageNode("Invalid") with
            {
                Page = new PageContent { Settings = new PageSettings { WidthMm = double.NaN } }
            };
            return Task.FromResult(new DocumentProject
            {
                Document = new ProjectDocument { Title = "Invalid", Nodes = [DocumentNode.Chapter("Chapter") with { Children = [page] }] }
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
        public Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProjectSaveResult> SaveAsync(string path, DocumentProject project, CancellationToken cancellationToken = default)
        {
            project = project with
            {
                Document = project.Document with { Title = "Mutated local value" },
                Assets = project.Assets.Clear()
            };
            throw new IOException("Expected persistence failure.");
        }
    }

    sealed class CallbackRepository(Func<Task> onSave) : IProjectRepository
    {
        public Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<ProjectSaveResult> SaveAsync(string path, DocumentProject project, CancellationToken cancellationToken = default)
        {
            await onSave();
            return new ProjectSaveResult(project);
        }
    }

    sealed class MutatingExporter : IDocumentExporter
    {
        public IReadOnlyCollection<string> SupportedExtensions { get; } = [".mutating"];

        public Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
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

    sealed class MalformedArtifactExporter : IDocumentExporter, IDocumentExportArtifactProvider
    {
        public IReadOnlyCollection<string> SupportedExtensions { get; } = [".txt"];
        public Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
        {
            File.WriteAllText(path, "new generation");
            File.WriteAllText(GetAuxiliaryDirectoryPaths(path).Single(), "not a directory");
            return Task.CompletedTask;
        }
        public IReadOnlyList<string> GetAuxiliaryDirectoryPaths(string documentPath)
            => [Path.Combine(Path.GetDirectoryName(documentPath)!, "export_assets.invalid")];
    }

    sealed class ImmediateStateCoordinator : IDocumentStateCoordinator
    {
        public void Register(Func<CancellationToken, Task> flushParticipant) { }
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    sealed class RecordingEditorGateway : IPageEditorGateway
    {
        public bool IsAttached => true;
        public EditorSynchronizationState SynchronizationState { get; set; }
        public Guid? LastPageId { get; private set; }
        public event EventHandler? ContentChanged { add { } remove { } }
        public event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted { add { } remove { } }
        public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<EditorPluginMessageEventArgs>? MessageReceived { add { } remove { } }

        public void ShowPage(PageContent page, DocumentSnapshot snapshot) => LastPageId = page.Id;
        public void Clear() => LastPageId = null;
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Focus() { }
        public void InsertContent(
            JsonObject node,
            JsonObject? assets = null,
            EditorInsertionPlacement placement = EditorInsertionPlacement.Selection)
        { }
        public void ExecuteCommand(string command, object? argument = null) { }
        public void SetZoom(double zoomFactor) { }
        public void Send(string pluginId, string messageType, JsonNode? payload = null, int contractVersion = 1) { }
    }

    sealed class TestAppPaths(string root) : IAppPaths
    {
        public string ApplicationDataDirectory => root;
        public string LogsDirectory => Path.Combine(root, "logs");
        public string CacheDirectory => Path.Combine(root, "cache");
        public string PluginsDirectory => Path.Combine(root, "plugins");
        public string PluginSettingsPath => Path.Combine(root, "plugin-settings.json");
        public string RecoveryDirectory => Path.Combine(root, "recovery");
    }

    sealed class EmptyProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry) { }
    }

    sealed class CommandProvider(string id, int order) : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
            => registry.AddCommand(new HostCommandContribution(id, id, _ => ValueTask.CompletedTask, Order: order));
    }

    sealed class ThrowingContributionProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
        {
            registry.AddCommand(new HostCommandContribution("failing.command", "Fail", _ => ValueTask.CompletedTask));
            throw new InvalidOperationException("Expected registration failure.");
        }
    }

    sealed class OrderedProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
        {
            registry.AddCommand(new HostCommandContribution("command.b", "B", _ => ValueTask.CompletedTask, Order: 20));
            registry.AddCommand(new HostCommandContribution("command.a", "A", _ => ValueTask.CompletedTask, Order: 10));
        }
    }

    sealed class EditorNodeProvider(string typeId, string editorNodeType) : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
            => registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                $"test.{typeId}", typeId, 1, editorNodeType,
                block => new JsonObject { ["type"] = editorNodeType, ["attrs"] = block.Data.DeepClone() },
                node => new PluginBlock { TypeId = typeId, Data = Payload(node.DeepClone().AsObject()) }));
    }

    sealed class DictionaryDefinitionProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
            => registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                "antoniodim.merd.dictionary.definition", "definition", 1, "definitionBlock",
                ToEditorNodeWithContext: (block, _) => new JsonObject
                {
                    ["type"] = "definitionBlock",
                    ["attrs"] = block.Data.ToJsonObject()
                },
                FromEditorNodeWithContext: (node, _) => PluginBlock.Create(
                    "antoniodim.merd.dictionary", "definition", 1,
                    PluginPayload.FromJsonObject((node["attrs"] as JsonObject)?.DeepClone().AsObject() ?? []))));
    }

    sealed class FileDropProvider(string id, string extension) : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
            => registry.AddFileDropHandler(new HostFileDropContribution(
                id, [extension], (_, _) => ValueTask.CompletedTask));
    }

    sealed class MigrationProvider : IHostContributionProvider
    {
        public void RegisterContributions(IPluginRegistry registry)
            => registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
                "test.migration.block", "block", 2, MinimumReadableSchemaVersion: 1,
                Migrate: (_, _) => throw new InvalidDataException("Expected migration failure.")));
    }

    sealed class MemoryPluginSettingsStore(PluginSettings? initial = null) : IPluginSettingsStore
    {
        private PluginSettings _settings = initial ?? new PluginSettings();
        public Task<PluginSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_settings);
        public Task SaveAsync(PluginSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return Task.CompletedTask;
        }
    }

    static class TestDirectories
    {
        private static readonly List<string> Pending = [];

        static TestDirectories()
            => AppDomain.CurrentDomain.ProcessExit += (_, _) => Cleanup();

        public static void Schedule(string path) => Pending.Add(path);

        public static void Cleanup()
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            foreach (var path in Pending.ToArray())
            {
                try
                {
                    if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                    Pending.Remove(path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Coverage instrumentation can retain a plug-in DLL until process exit.
                }
            }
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
        public event EventHandler<PluginDocumentChangedEventArgs>? Changed
        {
            add { }
            remove { }
        }

        public event EventHandler<PluginEditorMessageReceivedEventArgs>? MessageReceived
        {
            add { }
            remove { }
        }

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
        public ValueTask ShowInfoAsync(string message, string? title = null, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
        public ValueTask<bool> ConfirmAsync(string message, string? title = null, CancellationToken cancellationToken = default)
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
        }
    }

    static class TestCapabilities
    {
        public static readonly string[] Commands = ["commands"];
        public static readonly string[] Lifecycle = ["commands", "lifecycle"];
    }
}
