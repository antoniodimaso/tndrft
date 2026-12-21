using Avalonia.Controls;
using System.Collections.Specialized;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Docking;
using tndrft.Extensibility.Contracts;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class ToolbarLayoutPersistenceTests
{
    [Fact]
    public void ReorderingExistingGroupsDoesNotDetachTheirControls()
    {
        var toolbar = CreateToolbar();
        var surface = Assert.Single(Assert.IsType<Grid>(toolbar.Child).Children.OfType<StackPanel>());
        var first = Assert.IsType<ToolbarCommandGroup>(surface.Children[0]);
        var changes = new List<NotifyCollectionChangedAction>();
        surface.Children.CollectionChanged += (_, args) => changes.Add(args.Action);

        toolbar.ApplyPreferredOrder(["tndrft.core.toolbar.second", "tndrft.core.toolbar.first"]);

        Assert.Same(first, surface.Children[1]);
        Assert.Contains(NotifyCollectionChangedAction.Move, changes);
        Assert.DoesNotContain(changes, action => action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Reset);
    }

    [Fact]
    public async Task ToolbarLayoutRoundTripsAndRejectsUnknownData()
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-toolbar-");
        try
        {
            var path = Path.Combine(directory.FullName, "toolbar-layout.json");
            using var store = new ToolbarLayoutStore(path, new ToolbarTestClock());
            var state = new ToolbarLayoutState(
                ToolbarLayoutState.CurrentSchemaVersion,
                ["tndrft.core.toolbar.text", "test.plugin.toolbar"]);

            await store.SaveAsync(state);
            var restored = await store.LoadAsync();

            Assert.NotNull(restored);
            Assert.True(state.GroupOrder.SequenceEqual(restored!.GroupOrder));

            await File.WriteAllTextAsync(path, "{\"schemaVersion\":1,\"groupOrder\":[],\"unknown\":true}");
            await Assert.ThrowsAsync<ToolbarLayoutPersistenceException>(() => store.LoadAsync());
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public async Task ToolbarResetArchivesCorruptLayoutBeforePublishingDefault()
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-toolbar-reset-");
        try
        {
            var path = Path.Combine(directory.FullName, "toolbar-layout.json");
            const string corrupt = "{ not valid json }";
            await File.WriteAllTextAsync(path, corrupt);
            using var store = new ToolbarLayoutStore(path, new ToolbarTestClock());
            var reset = new ToolbarLayoutState(
                ToolbarLayoutState.CurrentSchemaVersion,
                ["tndrft.core.toolbar.paragraphs"]);

            var archivePath = await store.ArchiveAndSaveAsync(reset);

            Assert.NotNull(archivePath);
            Assert.Equal(corrupt, await File.ReadAllTextAsync(archivePath!));
            Assert.True(reset.GroupOrder.SequenceEqual((await store.LoadAsync())!.GroupOrder));
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public async Task InvalidResetDoesNotArchiveLastValidToolbarLayout()
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-toolbar-atomic-");
        try
        {
            var path = Path.Combine(directory.FullName, "toolbar-layout.json");
            using var store = new ToolbarLayoutStore(path, new ToolbarTestClock());
            var valid = new ToolbarLayoutState(
                ToolbarLayoutState.CurrentSchemaVersion,
                ["tndrft.core.toolbar.text"]);
            await store.SaveAsync(valid);
            var invalid = new ToolbarLayoutState(
                ToolbarLayoutState.CurrentSchemaVersion,
                ["duplicate.group", "duplicate.group"]);

            await Assert.ThrowsAsync<InvalidDataException>(() => store.ArchiveAndSaveAsync(invalid));

            Assert.True(valid.GroupOrder.SequenceEqual((await store.LoadAsync())!.GroupOrder));
            Assert.Empty(Directory.GetFiles(directory.FullName, "*.archive-*.json"));
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public void ToolbarOrderReconciliationPreservesDisabledAndRemovesUninstalledGroups()
    {
        var stored = new[]
        {
            "tndrft.core.toolbar.text",
            "test.disabled.toolbar",
            "test.removed.toolbar",
            "tndrft.core.toolbar.paragraphs"
        };
        var active = new[]
        {
            "tndrft.core.toolbar.paragraphs",
            "tndrft.core.toolbar.text",
            "test.new.toolbar"
        };
        var installed = new[]
        {
            Entry("test.disabled", PluginState.Disabled),
            Entry("test.new", PluginState.Active)
        };

        var reconciled = ToolbarLayoutCoordinator.Reconcile(stored, active, installed);

        Assert.Equal(
            [
                "tndrft.core.toolbar.text",
                "test.disabled.toolbar",
                "tndrft.core.toolbar.paragraphs",
                "test.new.toolbar"
            ],
            reconciled);
    }

    [Fact]
    public async Task FailedToolbarResetRestoresLastPersistedOrderAndReportsTypedError()
    {
        var toolbar = CreateToolbar();
        var store = new FailingToolbarLayoutStore(new ToolbarLayoutState(
            ToolbarLayoutState.CurrentSchemaVersion,
            ["tndrft.core.toolbar.second", "tndrft.core.toolbar.first"]));
        var errors = new RecordingErrorHandler();
        using var coordinator = new ToolbarLayoutCoordinator(
            toolbar,
            store,
            new EmptyPluginCatalog(),
            new ToolbarMessageService(),
            errors);
        await coordinator.InitializeAsync();
        store.FailArchiveAndSave = true;

        await coordinator.ResetAsync();

        Assert.Equal(
            ["tndrft.core.toolbar.second", "tndrft.core.toolbar.first"],
            toolbar.OrderedGroupIds);
        Assert.IsType<ToolbarLayoutPersistenceException>(Assert.Single(errors.Exceptions));
    }

    private static PluginCatalogEntry Entry(string id, PluginState state)
        => new(
            new PluginMetadata(id, id, "tests", new Version(1, 0)),
            PluginOrigin.External,
            state,
            state == PluginState.Active,
            state != PluginState.Disabled,
            ["toolbar"],
            id);

    private sealed class ToolbarTestClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 9, 10, 12, 0, 0, TimeSpan.Zero);
    }

    private static WorkspaceToolbarPanel CreateToolbar()
    {
        var first = new ToolbarCommandGroup
        {
            GroupId = "tndrft.core.toolbar.first",
            Title = "First",
            Child = new ToolbarCommandLayout()
        };
        var second = new ToolbarCommandGroup
        {
            GroupId = "tndrft.core.toolbar.second",
            Title = "Second",
            Child = new ToolbarCommandLayout()
        };
        var initial = new StackPanel { Children = { first, second } };
        var toolbar = new WorkspaceToolbarPanel { Child = initial };
        toolbar.InitializeCoreGroups([first, second]);
        return toolbar;
    }

    private sealed class FailingToolbarLayoutStore(ToolbarLayoutState initial) : IToolbarLayoutStore
    {
        public bool FailArchiveAndSave { get; set; }
        public Task<ToolbarLayoutState?> LoadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<ToolbarLayoutState?>(initial);
        public Task SaveAsync(ToolbarLayoutState state, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public Task<string?> ArchiveAndSaveAsync(
            ToolbarLayoutState state,
            CancellationToken cancellationToken = default)
            => FailArchiveAndSave
                ? Task.FromException<string?>(new ToolbarLayoutPersistenceException("Expected failure."))
                : Task.FromResult<string?>(null);
        public void Dispose() { }
    }

    private sealed class EmptyPluginCatalog : IPluginCatalog
    {
        public IReadOnlyList<PluginCatalogEntry> Entries => [];
        public Task SetEnabledAsync(string pluginId, bool enabled, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class ToolbarMessageService : IMessageService
    {
        public Task ShowInfoAsync(string message, string? title = null) => Task.CompletedTask;
        public Task ShowErrorAsync(string message, string? title = null) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message, string? title = null) => Task.FromResult(false);
        public Task<UnsavedChangesChoice> AskSaveChangesAsync(string message = "Save changes before continuing?", string? title = null)
            => Task.FromResult(UnsavedChangesChoice.Cancel);
        public Task<string?> PromptAsync(string message, string initialValue = "", string? title = null)
            => Task.FromResult<string?>(null);
        public Task<string?> PromptMultilineAsync(string message, string initialValue = "", string? title = null)
            => Task.FromResult<string?>(null);
    }

    private sealed class RecordingErrorHandler : IErrorHandler
    {
        public List<Exception> Exceptions { get; } = [];
        public string LogsDirectory => string.Empty;
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true)
            => Exceptions.Add(exception);
    }
}
