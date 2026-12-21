using System.Collections.Immutable;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Infrastructure.Storage;
using tndrft.Kernel;
using Microsoft.Data.Sqlite;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class V11WorkspaceTests
{
    [Fact]
    public async Task CommandIsCommittedBeforeSessionPublishesAndCanBeReadBack()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            var workspace = new SqliteWorkspaceStore(paths);
            var session = new DocumentSession(workspace: workspace);
            var page = DocumentNode.PageNode("Page");
            var project = DocumentProject.Rehydrate(new ProjectDocument { Title = "Workspace", Nodes = [page] }, []);
            await session.LoadDocumentAsync(project, "workspace.tndrft", false);
            var replacement = PageContent.Create([tndrft.Domain.Blocks.ParagraphBlock.FromText("committed")]);

            var result = await session.ExecuteAsync(new ReplacePageContentCommand(page.Page!.Id, replacement));
            Assert.True(result.Succeeded, result.Error);
            var restored = await workspace.LoadWorkingCopyAsync();
            Assert.Equal("committed", restored.Document.FindNode(page.Id)!.Page!.Blocks[0] switch
            {
                tndrft.Domain.Blocks.ParagraphBlock paragraph => paragraph.PlainText,
                _ => string.Empty
            });
            Assert.Equal(session.ChangeVersion, SqliteWorkspaceRevision(workspace.WorkspaceDirectory!));
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task FailedWorkspaceCommitDoesNotPublishOrKeepTheMutation()
    {
        var workspace = new ThrowingWorkspace();
        var session = new DocumentSession(workspace: workspace);
        var page = DocumentNode.PageNode("Page");
        await session.LoadDocumentAsync(DocumentProject.Rehydrate(new ProjectDocument { Title = "Rollback", Nodes = [page] }, []), null, false);
        var revisionBefore = session.ChangeVersion;
        var changed = 0;
        session.DocumentChanged += (_, _) => changed++;

        var result = await session.ExecuteAsync(new ReplacePageContentCommand(
            page.Page!.Id, PageContent.Create([tndrft.Domain.Blocks.ParagraphBlock.FromText("must rollback")])));

        Assert.False(result.Succeeded);
        Assert.Equal(0, changed);
        Assert.Equal(revisionBefore, session.ChangeVersion);
        var paragraph = Assert.IsType<tndrft.Domain.Blocks.ParagraphBlock>(session.Snapshot.FindNode(page.Id)!.Page!.Blocks[0]);
        Assert.Equal(string.Empty, paragraph.PlainText);
    }

    [Fact]
    public async Task InitialDocumentIsBackedBeforeTheEditorCanFlushIt()
    {
        var workspace = new RecordingWorkspace();
        var session = new DocumentSession(workspace: workspace);
        var page = session.Snapshot.FindFirstPage()!;

        await workspace.Initialized.Task;
        Assert.NotNull(workspace.OpenedDocumentId);
        Assert.Equal(session.Snapshot.DocumentId, workspace.OpenedDocumentId);
        Assert.True((await session.ExecuteAsync(new ReplacePageContentCommand(
            page.Page!.Id, PageContent.Create([ParagraphBlock.FromText("initial")])))).Succeeded);
        Assert.Equal(1, workspace.CommitCount);
    }

    [Fact]
    public async Task WorkspaceInvariantFailureIsReturnedInsteadOfEscapingTheEditorEvent()
    {
        var workspace = new InvalidStateWorkspace();
        var session = new DocumentSession(workspace: workspace);
        var page = session.Snapshot.FindFirstPage()!;

        var result = await session.ExecuteAsync(new ReplacePageContentCommand(
            page.Page!.Id, PageContent.Create([ParagraphBlock.FromText("must not escape")])));

        Assert.False(result.Succeeded);
        Assert.Contains("workspace", result.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, Assert.IsType<ParagraphBlock>(
            session.Snapshot.FindNode(page.Id)!.Page!.Blocks[0]).PlainText);
    }

    [Fact]
    public async Task WorkspaceCreatesRelationalTablesFtsAndBoundedPageCache()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            var pages = Enumerable.Range(0, 12).Select(index => DocumentNode.PageNode($"Page {index}")).ToImmutableArray();
            var project = DocumentProject.Rehydrate(new ProjectDocument { Title = "FTS", Nodes = pages }, []);
            var workspace = new SqliteWorkspaceStore(paths);
            await workspace.OpenAsync("fts.tndrft", project, 1);

            foreach (var page in pages) _ = await workspace.LoadPageAsync(page.Id);
            Assert.Equal(8, workspace.CachedPageCount);

            using (var connection = new SqliteConnection($"Data Source={Path.Combine(workspace.WorkspaceDirectory!, "workspace.db")};Mode=ReadOnly"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('nodes', 'pages', 'asset_catalog', 'search_index');";
                Assert.Equal(4L, command.ExecuteScalar());
            }
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task WorkspaceInvalidatesOnlyTheChangedPageInTheLruCache()
    {
        var root = CreateRoot();
        try
        {
            var first = DocumentNode.PageNode("First");
            var second = DocumentNode.PageNode("Second");
            var project = DocumentProject.Rehydrate(
                new ProjectDocument { Title = "Cache", Nodes = [first, second] }, []);
            var workspace = new SqliteWorkspaceStore(new TestPaths(root));
            var session = new DocumentSession(workspace: workspace);
            await session.LoadDocumentAsync(project, "cache.tndrft", false);

            Assert.NotNull(await workspace.LoadPageAsync(first.Id));
            Assert.NotNull(await workspace.LoadPageAsync(second.Id));
            Assert.Equal(2, workspace.CachedPageCount);

            var replacement = first.Page!.WithBlocks([ParagraphBlock.FromText("changed")]);
            var result = await session.ExecuteAsync(new ReplacePageContentCommand(first.Page!.Id, replacement));
            Assert.True(result.Succeeded, result.Error);

            Assert.Equal(1, workspace.CachedPageCount);
            Assert.NotNull(await workspace.LoadPageAsync(second.Id));
            Assert.Equal(1, workspace.CachedPageCount);
            Assert.NotNull(await workspace.LoadPageAsync(first.Id));
            Assert.Equal(2, workspace.CachedPageCount);
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task PluginSearchProjectionIsOptionalAndProviderFailuresFallBackToSafeText()
    {
        var root = CreateRoot();
        try
        {
            var page = DocumentNode.PageNode("Page").WithPage(
                DocumentNode.PageNode("Page").Page!.WithBlocks([
                    PluginBlock.Create(
                        "test.plugin", "widget", 1, PluginPayload.FromJson("{\"value\":\"opaque\"}"),
                        recoveryRepresentation: PluginRecoveryRepresentation.Create("Fallback text"))
                ]));
            var project = DocumentProject.Rehydrate(new ProjectDocument { Title = "FTS", Nodes = [page] }, []);
            var workspace = new SqliteWorkspaceStore(new TestPaths(root), searchTextProvider: new ThrowingSearchProvider());

            await workspace.OpenAsync("fts.tndrft", project, 1);

            using var connection = new SqliteConnection($"Data Source={Path.Combine(workspace.WorkspaceDirectory!, "workspace.db")};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM search_index WHERE search_index MATCH 'Fallback';";
            Assert.Equal(1L, command.ExecuteScalar());
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task OlderPackageCompletionCannotHideNewerWorkingCopy()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            var source = Path.Combine(root, "source.tndrft");
            var project = DocumentProject.CreateNew("Recovery");
            var workspace = new SqliteWorkspaceStore(paths);
            await workspace.OpenAsync(source, project, 1);
            await workspace.CommitAsync(project, 2);
            await workspace.MarkPackageStatusAsync("updated", 1);

            var recovered = await new SqliteWorkspaceStore(paths).TryRecoverAsync(source);

            Assert.NotNull(recovered);
        }
        finally { DeleteRoot(root); }
    }

    private static long SqliteWorkspaceRevision(string directory)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(directory, "workspace.db")};Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT revision FROM project_metadata WHERE singleton = 1;";
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"tndrft-v11-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteRoot(string root)
    {
        SqliteConnection.ClearAllPools();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 9)
            {
                Thread.Sleep(50);
            }
        }
    }

    private sealed class TestPaths(string root) : IAppPaths
    {
        public string ApplicationDataDirectory => root;
        public string LogsDirectory => Path.Combine(root, "Logs");
        public string CacheDirectory => Path.Combine(root, "Cache");
        public string PluginsDirectory => Path.Combine(root, "Plugins");
        public string PluginSettingsPath => Path.Combine(root, "plugins.json");
        public string RecoveryDirectory => Path.Combine(root, "Recovery");
        public string WorkspacesDirectory => Path.Combine(root, "Workspaces");
    }

    private sealed class ThrowingWorkspace : IProjectWorkspace
    {
        public string? WorkspaceDirectory => null;
        public Task OpenAsync(string? sourcePath, DocumentProject project, long revision, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CommitAsync(DocumentProject project, long revision, CancellationToken cancellationToken = default) => Task.FromException(new IOException("test failure"));
        public Task SetActivePageAsync(Guid? pageNodeId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class InvalidStateWorkspace : IProjectWorkspace
    {
        public string? WorkspaceDirectory => null;
        public Task OpenAsync(string? sourcePath, DocumentProject project, long revision, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CommitAsync(DocumentProject project, long revision, CancellationToken cancellationToken = default)
            => Task.FromException(new InvalidOperationException("workspace is not active"));
        public Task SetActivePageAsync(Guid? pageNodeId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class RecordingWorkspace : IProjectWorkspace
    {
        public string? WorkspaceDirectory => null;
        public Guid? OpenedDocumentId { get; private set; }
        public int CommitCount { get; private set; }
        public TaskCompletionSource Initialized { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task OpenAsync(string? sourcePath, DocumentProject project, long revision, CancellationToken cancellationToken = default)
        {
            OpenedDocumentId = project.Document.Id;
            Initialized.TrySetResult();
            return Task.CompletedTask;
        }
        public Task CommitAsync(DocumentProject project, long revision, CancellationToken cancellationToken = default)
        {
            CommitCount++;
            return Task.CompletedTask;
        }
        public Task SetActivePageAsync(Guid? pageNodeId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ThrowingSearchProvider : IPluginSearchTextProvider
    {
        public string? GetBlockText(string pluginId, string typeId, int schemaVersion, PluginPayload payload)
            => throw new InvalidOperationException("provider failure");

        public string? GetInlineText(string pluginId, string typeId, int schemaVersion, PluginPayload payload)
            => throw new InvalidOperationException("provider failure");
    }
}
