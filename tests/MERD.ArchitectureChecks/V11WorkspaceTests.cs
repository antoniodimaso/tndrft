using System.Collections.Immutable;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Infrastructure.Storage;
using MERD.Kernel;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class V11WorkspaceTests
{
    [Fact]
    public void CommandIsCommittedBeforeSessionPublishesAndCanBeReadBack()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            var workspace = new SqliteWorkspaceStore(paths);
            var session = new DocumentSession(workspace: workspace);
            var page = DocumentNode.PageNode("Page");
            var project = DocumentProject.Rehydrate(new ProjectDocument { Title = "Workspace", Nodes = [page] }, []);
            session.LoadDocument(project, "workspace.merd", false);
            var replacement = PageContent.Create([MERD.Domain.Blocks.ParagraphBlock.FromText("committed")]);

            var result = session.Execute(new ReplacePageContentCommand(page.Page!.Id, replacement));
            Assert.True(result.Succeeded, result.Error);
            var restored = workspace.LoadWorkingCopy();
            Assert.Equal("committed", restored.Document.FindNode(page.Id)!.Page!.Blocks[0] switch
            {
                MERD.Domain.Blocks.ParagraphBlock paragraph => paragraph.PlainText,
                _ => string.Empty
            });
            Assert.Equal(session.ChangeVersion, SqliteWorkspaceRevision(workspace.WorkspaceDirectory!));
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public void FailedWorkspaceCommitDoesNotPublishOrKeepTheMutation()
    {
        var workspace = new ThrowingWorkspace();
        var session = new DocumentSession(workspace: workspace);
        var page = DocumentNode.PageNode("Page");
        session.LoadDocument(DocumentProject.Rehydrate(new ProjectDocument { Title = "Rollback", Nodes = [page] }, []), null, false);
        var revisionBefore = session.ChangeVersion;
        var changed = 0;
        session.DocumentChanged += (_, _) => changed++;

        var result = session.Execute(new ReplacePageContentCommand(
            page.Page!.Id, PageContent.Create([MERD.Domain.Blocks.ParagraphBlock.FromText("must rollback")])));

        Assert.False(result.Succeeded);
        Assert.Equal(0, changed);
        Assert.Equal(revisionBefore, session.ChangeVersion);
        var paragraph = Assert.IsType<MERD.Domain.Blocks.ParagraphBlock>(session.Snapshot.FindNode(page.Id)!.Page!.Blocks[0]);
        Assert.Equal(string.Empty, paragraph.PlainText);
    }

    [Fact]
    public void InitialDocumentIsBackedBeforeTheEditorCanFlushIt()
    {
        var workspace = new RecordingWorkspace();
        var session = new DocumentSession(workspace: workspace);
        var page = session.Snapshot.FindFirstPage()!;

        Assert.NotNull(workspace.OpenedDocumentId);
        Assert.Equal(session.Snapshot.DocumentId, workspace.OpenedDocumentId);
        Assert.True(session.Execute(new ReplacePageContentCommand(
            page.Page!.Id, PageContent.Create([ParagraphBlock.FromText("initial")]))).Succeeded);
        Assert.Equal(1, workspace.CommitCount);
    }

    [Fact]
    public void WorkspaceInvariantFailureIsReturnedInsteadOfEscapingTheEditorEvent()
    {
        var workspace = new InvalidStateWorkspace();
        var session = new DocumentSession(workspace: workspace);
        var page = session.Snapshot.FindFirstPage()!;

        var result = session.Execute(new ReplacePageContentCommand(
            page.Page!.Id, PageContent.Create([ParagraphBlock.FromText("must not escape")])));

        Assert.False(result.Succeeded);
        Assert.Contains("workspace", result.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, Assert.IsType<ParagraphBlock>(
            session.Snapshot.FindNode(page.Id)!.Page!.Blocks[0]).PlainText);
    }

    [Fact]
    public void WorkspaceCreatesRelationalTablesFtsAndBoundedPageCache()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            var pages = Enumerable.Range(0, 12).Select(index => DocumentNode.PageNode($"Page {index}")).ToImmutableArray();
            var project = DocumentProject.Rehydrate(new ProjectDocument { Title = "FTS", Nodes = pages }, []);
            var workspace = new SqliteWorkspaceStore(paths);
            workspace.Open("fts.merd", project, 1);

            foreach (var page in pages) _ = workspace.LoadPage(page.Id);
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
    public void WorkspaceInvalidatesOnlyTheChangedPageInTheLruCache()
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
            session.LoadDocument(project, "cache.merd", false);

            Assert.NotNull(workspace.LoadPage(first.Id));
            Assert.NotNull(workspace.LoadPage(second.Id));
            Assert.Equal(2, workspace.CachedPageCount);

            var replacement = first.Page!.WithBlocks([ParagraphBlock.FromText("changed")]);
            var result = session.Execute(new ReplacePageContentCommand(first.Page!.Id, replacement));
            Assert.True(result.Succeeded, result.Error);

            Assert.Equal(1, workspace.CachedPageCount);
            Assert.NotNull(workspace.LoadPage(second.Id));
            Assert.Equal(1, workspace.CachedPageCount);
            Assert.NotNull(workspace.LoadPage(first.Id));
            Assert.Equal(2, workspace.CachedPageCount);
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public void PluginSearchProjectionIsOptionalAndProviderFailuresFallBackToSafeText()
    {
        var root = CreateRoot();
        try
        {
            var page = DocumentNode.PageNode("Page").WithPage(
                DocumentNode.PageNode("Page").Page!.WithBlocks([
                    PluginBlock.Create(
                        "test.plugin", "widget", 1, PluginPayload.FromJson("{\"value\":\"opaque\"}"),
                        fallback: PluginRecoveryRepresentation.Create("Fallback text"))
                ]));
            var project = DocumentProject.Rehydrate(new ProjectDocument { Title = "FTS", Nodes = [page] }, []);
            var workspace = new SqliteWorkspaceStore(new TestPaths(root), searchTextProvider: new ThrowingSearchProvider());

            workspace.Open("fts.merd", project, 1);

            using var connection = new SqliteConnection($"Data Source={Path.Combine(workspace.WorkspaceDirectory!, "workspace.db")};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM search_index WHERE search_index MATCH 'Fallback';";
            Assert.Equal(1L, command.ExecuteScalar());
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public void OlderPackageCompletionCannotHideNewerWorkingCopy()
    {
        var root = CreateRoot();
        try
        {
            var paths = new TestPaths(root);
            var source = Path.Combine(root, "source.merd");
            var project = DocumentProject.CreateNew("Recovery");
            var workspace = new SqliteWorkspaceStore(paths);
            workspace.Open(source, project, 1);
            workspace.Commit(project, 2);
            workspace.MarkPackageStatus("updated", 1);

            var recovered = new SqliteWorkspaceStore(paths).TryRecover(source);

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
        var root = Path.Combine(Path.GetTempPath(), $"merd-v11-{Guid.NewGuid():N}");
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
        public void Open(string? sourcePath, DocumentProject project, long revision) { }
        public void Commit(DocumentProject project, long revision) => throw new IOException("test failure");
        public void SetActivePage(Guid? pageNodeId) { }
    }

    private sealed class InvalidStateWorkspace : IProjectWorkspace
    {
        public string? WorkspaceDirectory => null;
        public void Open(string? sourcePath, DocumentProject project, long revision) { }
        public void Commit(DocumentProject project, long revision)
            => throw new InvalidOperationException("workspace is not active");
        public void SetActivePage(Guid? pageNodeId) { }
    }

    private sealed class RecordingWorkspace : IProjectWorkspace
    {
        public string? WorkspaceDirectory => null;
        public Guid? OpenedDocumentId { get; private set; }
        public int CommitCount { get; private set; }
        public void Open(string? sourcePath, DocumentProject project, long revision)
            => OpenedDocumentId = project.Document.Id;
        public void Commit(DocumentProject project, long revision) => CommitCount++;
        public void SetActivePage(Guid? pageNodeId) { }
    }

    private sealed class ThrowingSearchProvider : IPluginSearchTextProvider
    {
        public string? GetBlockText(string pluginId, string typeId, int schemaVersion, PluginPayload payload)
            => throw new InvalidOperationException("provider failure");

        public string? GetInlineText(string pluginId, string typeId, int schemaVersion, PluginPayload payload)
            => throw new InvalidOperationException("provider failure");
    }
}
