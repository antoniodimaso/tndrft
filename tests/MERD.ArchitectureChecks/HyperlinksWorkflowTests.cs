using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Kernel;
using MERD.Plugin.Hyperlinks;
using MERD.Plugin.SDK;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class HyperlinksWorkflowTests
{
    [Fact]
    public void DeepPagePathUsesTheSameStableTextAndSnapshotCatalog()
    {
        var page = new PluginDocumentNodeSnapshot(
            Guid.NewGuid(), "Deep page", PluginDocumentNodeKind.Page, Guid.NewGuid(), [], []);
        var titles = new List<string>();
        for (var index = 8; index >= 1; index--)
        {
            var title = $"Section {index}";
            titles.Add(title);
            page = new PluginDocumentNodeSnapshot(
                Guid.NewGuid(), title, PluginDocumentNodeKind.Section, null, [], [page]);
        }
        titles.Reverse();
        titles.Add("Deep page");
        var snapshot = new PluginDocumentSnapshot(
            Guid.NewGuid(), "Deep document", 1, page.Children[0].NodeId, [page], []);

        var pages = HyperlinkWorkflow.Pages(snapshot);
        Assert.Equal(string.Join(" / ", titles), Assert.Single(pages).Path);
        Assert.Same(pages, HyperlinkWorkflow.Pages(snapshot));
    }

    [Fact]
    public async Task WorkflowCreatesEveryDestinationAndPreservesStableBookmarkIds()
    {
        var fixture = new HyperlinkFixture();
        var snapshot = fixture.Snapshot;
        var selected = new PluginEditorSelectionSnapshot(fixture.SourcePageId, "selected text", false);

        Assert.Contains(HyperlinkWorkflow.Pages(snapshot), page =>
            page.NodeId == fixture.TargetPageId && page.Path == "Algorithms / Theorems");
        Assert.Contains(HyperlinkWorkflow.Bookmarks(snapshot), bookmark =>
            bookmark.AnnotationId == fixture.BookmarkId
            && bookmark.TargetId == fixture.BookmarkTargetId
            && bookmark.Name == "Main theorem"
            && bookmark.PagePath == "Algorithms / Theorems");
        Assert.False(HyperlinkWorkflow.IsBookmarkNameAvailable(snapshot, "  MAIN   theorem "));
        Assert.True(HyperlinkWorkflow.IsBookmarkNameAvailable(
            snapshot, "main theorem", fixture.BookmarkId));

        var external = await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, selected, HyperlinkCreationMode.ExternalLink,
            "https://example.test/path");
        Assert.True(external.Succeeded, external.Error);
        AssertPayload(fixture.LastApplied.Payload, "link", "url", url: "https://example.test/path");

        var page = await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, selected, HyperlinkCreationMode.PageLink,
            fixture.TargetPageId.ToString("D"));
        Assert.True(page.Succeeded, page.Error);
        AssertPayload(fixture.LastApplied.Payload, "link", "page", pageNodeId: fixture.TargetPageId);

        var bookmarkLink = await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, selected, HyperlinkCreationMode.BookmarkLink,
            fixture.BookmarkTargetId.ToString("D"));
        Assert.True(bookmarkLink.Succeeded, bookmarkLink.Error);
        AssertPayload(fixture.LastApplied.Payload, "link", "anchor", anchorId: fixture.BookmarkTargetId);

        var bookmark = await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, selected, HyperlinkCreationMode.Bookmark,
            "  Secondary   theorem ");
        Assert.True(bookmark.Succeeded, bookmark.Error);
        Assert.Equal(bookmark.AnnotationId, fixture.LastApplied.AnnotationId);
        AssertPayload(
            fixture.LastApplied.Payload, "anchor", string.Empty,
            anchorId: fixture.LastApplied.AnnotationId, name: "Secondary theorem");

        var collapsed = new PluginEditorSelectionSnapshot(fixture.SourcePageId, string.Empty, true);
        var inserted = await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, collapsed, HyperlinkCreationMode.ExternalLink,
            "https://example.test", "Example");
        Assert.True(inserted.Succeeded, inserted.Error);
        Assert.Equal("Example", fixture.LastInserted.Text);

        var requestCount = fixture.EditorRequests.Count;
        Assert.False((await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, collapsed, HyperlinkCreationMode.Bookmark,
            "Collapsed bookmark")).Succeeded);
        Assert.False((await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, selected, HyperlinkCreationMode.Bookmark,
            " main THEOREM ")).Succeeded);
        Assert.False((await HyperlinkWorkflow.CreateAsync(
            fixture.Context, snapshot, selected, HyperlinkCreationMode.BookmarkLink,
            Guid.NewGuid().ToString("D"))).Succeeded);
        Assert.Equal(requestCount, fixture.EditorRequests.Count);
    }

    [Fact]
    public async Task ActivationUsesDestinationSpecificNavigation()
    {
        var fixture = new HyperlinkFixture();
        var plugin = new HyperlinksPlugin();
        await plugin.InitializeAsync(fixture.Context);
        try
        {
            fixture.Activate(HyperlinkPayload.LinkToPage(fixture.TargetPageId));
            await WaitUntilAsync(() => fixture.DocumentRequests.Count == 1);
            Assert.Equal(fixture.TargetPageId,
                Assert.IsType<SelectPluginPageRequest>(fixture.DocumentRequests[0]).PageNodeId);
            Assert.Empty(fixture.EditorRequests.OfType<RevealPluginAnnotationRequest>());

            fixture.ClearRequests();
            fixture.Activate(HyperlinkPayload.LinkToAnchor(fixture.BookmarkTargetId, "Old name"));
            await WaitUntilAsync(() => fixture.EditorRequests.OfType<RevealPluginAnnotationRequest>().Any());
            Assert.Equal(fixture.TargetPageId,
                Assert.IsType<SelectPluginPageRequest>(Assert.Single(fixture.DocumentRequests)).PageNodeId);
            var reveal = Assert.Single(fixture.EditorRequests.OfType<RevealPluginAnnotationRequest>());
            Assert.Equal(fixture.BookmarkId, reveal.AnnotationId);
            Assert.Equal(fixture.TargetPageId, reveal.PageNodeId);

            fixture.ClearRequests();
            fixture.Activate(HyperlinkPayload.LinkToUrl("https://example.test"));
            await WaitUntilAsync(() => fixture.OpenedUris.Count == 1);
            Assert.Equal("https://example.test", fixture.OpenedUris[0]);

            fixture.ClearRequests();
            fixture.Snapshot = fixture.Snapshot with { InlineAnnotations = [] };
            fixture.Activate(HyperlinkPayload.LinkToAnchor(fixture.BookmarkTargetId));
            await WaitUntilAsync(() => fixture.Warnings.Count != 0);
            Assert.Empty(fixture.DocumentRequests);
            Assert.Empty(fixture.EditorRequests);
        }
        finally
        {
            await plugin.ShutdownAsync();
        }
    }

    private static void AssertPayload(
        PluginPayload payload,
        string kind,
        string target,
        Guid? pageNodeId = null,
        Guid? anchorId = null,
        string? url = null,
        string? name = null)
    {
        Assert.True(HyperlinkPayload.TryRead(payload, out var value));
        Assert.Equal(kind, value.Kind);
        Assert.Equal(target, value.Target);
        Assert.Equal(pageNodeId, value.PageNodeId);
        Assert.Equal(anchorId, value.AnchorId);
        if (url is not null) Assert.Equal(url, value.Url);
        if (name is not null) Assert.Equal(name, value.Name);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for Hyperlinks lifecycle work.");
            await Task.Delay(10);
        }
    }

    private sealed class HyperlinkFixture :
        IPluginDocumentCapability,
        IPluginEditorCapability,
        IPluginAssetCapability,
        IPluginInteractionCapability,
        IPluginSettingsCapability,
        IPluginLogger,
        IPluginClock
    {
        private EventHandler<PluginEditorMessageReceivedEventArgs>? _editorMessage;

        public HyperlinkFixture()
        {
            SourcePageId = Guid.NewGuid();
            TargetPageId = Guid.NewGuid();
            BookmarkId = Guid.NewGuid();
            BookmarkTargetId = Guid.NewGuid();
            var source = Page(SourcePageId, "Current page");
            var target = Page(TargetPageId, "Theorems");
            var chapter = new PluginDocumentNodeSnapshot(
                Guid.NewGuid(), "Algorithms", PluginDocumentNodeKind.Section, null, [], [target]);
            var bookmark = new PluginInlineAnnotationSnapshot(
                BookmarkId, TargetPageId, target.PageContentId!.Value, Guid.NewGuid(),
                "the theorem", HyperlinksPlugin.PluginId, HyperlinkPayload.TypeId,
                HyperlinkPayload.CurrentSchemaVersion,
                HyperlinkPayload.Anchor(BookmarkTargetId, "Main theorem"));
            Snapshot = new PluginDocumentSnapshot(
                Guid.NewGuid(), "Notes", 1, SourcePageId, [source, chapter], [], [bookmark]);
            Context = new PluginContext(
                HyperlinksPlugin.PluginId, this, this, this, this, this, this, this,
                CancellationToken.None);
        }

        public Guid SourcePageId { get; }
        public Guid TargetPageId { get; }
        public Guid BookmarkId { get; }
        public Guid BookmarkTargetId { get; }
        public PluginContext Context { get; }
        public PluginDocumentSnapshot Snapshot { get; set; }
        public List<PluginDocumentRequest> DocumentRequests { get; } = [];
        public List<PluginEditorRequest> EditorRequests { get; } = [];
        public List<string> OpenedUris { get; } = [];
        public List<string> Warnings { get; } = [];
        public ApplyPluginInlineMarkRequest LastApplied
            => Assert.IsType<ApplyPluginInlineMarkRequest>(EditorRequests[^1]);
        public InsertPluginInlineMarkTextRequest LastInserted
            => Assert.IsType<InsertPluginInlineMarkTextRequest>(EditorRequests[^1]);
        public bool IsPageSelected => true;
        public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch;
        public event EventHandler<PluginDocumentChangedEventArgs>? Changed { add { } remove { } }
        public event EventHandler<PluginEditorMessageReceivedEventArgs>? MessageReceived
        {
            add => _editorMessage += value;
            remove => _editorMessage -= value;
        }

        public ValueTask<PluginDocumentSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Snapshot);

        public ValueTask<PluginOperationResult> ExecuteAsync(
            PluginDocumentRequest request, CancellationToken cancellationToken = default)
        {
            DocumentRequests.Add(request);
            return ValueTask.FromResult(PluginOperationResult.Success());
        }

        public ValueTask<PluginOperationResult> ExecuteAsync(
            PluginEditorRequest request, CancellationToken cancellationToken = default)
        {
            EditorRequests.Add(request);
            return ValueTask.FromResult(PluginOperationResult.Success());
        }

        public void Activate(PluginPayload data)
        {
            var payload = PluginPayload.FromJsonObject(new JsonObject
            {
                ["annotationId"] = Guid.NewGuid().ToString("D"),
                ["data"] = data.ToJsonObject(),
                ["pageId"] = SourcePageId.ToString("D")
            });
            _editorMessage?.Invoke(this, new PluginEditorMessageReceivedEventArgs(
                "hyperlinkActivated", payload, 1, Guid.NewGuid().ToString("N"),
                SourcePageId, 1));
        }

        public void ClearRequests()
        {
            DocumentRequests.Clear();
            EditorRequests.Clear();
            OpenedUris.Clear();
            Warnings.Clear();
        }

        public ValueTask<PluginOperationResult> OpenExternalUriAsync(
            string uri, CancellationToken cancellationToken = default)
        {
            OpenedUris.Add(uri);
            return ValueTask.FromResult(PluginOperationResult.Success());
        }

        public ValueTask<PluginAssetInfo?> FindAsync(Guid assetId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<PluginAssetInfo?>(null);
        public ValueTask<Stream?> OpenReadAsync(Guid assetId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<Stream?>(null);
        public ValueTask<PluginOperationResult<Guid>> ImportAsync(
            PluginAssetImportRequest request, CancellationToken cancellationToken = default)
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
        public void Warn(string message) => Warnings.Add(message);
        public void LogError(Exception exception, string message)
            => throw new Xunit.Sdk.XunitException($"Unexpected Hyperlinks error while attempting to {message}: {exception}");

        private static PluginDocumentNodeSnapshot Page(Guid nodeId, string title)
            => new(nodeId, title, PluginDocumentNodeKind.Page, Guid.NewGuid(), [], []);
    }
}
