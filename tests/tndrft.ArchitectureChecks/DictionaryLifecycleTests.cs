using System.Collections.Immutable;
using System.Text.Json;
using tndrft.Kernel;
using tndrft.Plugin.Dictionary;
using tndrft.Plugin.SDK;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class DictionaryLifecycleTests
{
    [Fact]
    public void DictionaryListReconcilesByStableIdentityAcrossFilteringReorderingAndCollapse()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var first = Entry(firstId, "Alpha", 0);
        var second = Entry(secondId, "Beta", 1);
        var model = new DictionaryListModel();

        model.Reconcile([first, second], new HashSet<Guid> { firstId, secondId }, new HashSet<string>());
        var firstRow = model.FindEntry(firstId);
        var secondRow = model.FindEntry(secondId);
        Xunit.Assert.NotNull(firstRow);
        Xunit.Assert.NotNull(secondRow);

        model.Reconcile([second, first], new HashSet<Guid> { firstId, secondId }, new HashSet<string>());
        Xunit.Assert.Same(firstRow, model.FindEntry(firstId));
        Xunit.Assert.Same(secondRow, model.FindEntry(secondId));

        model.Reconcile([second, first], new HashSet<Guid> { secondId }, new HashSet<string>());
        Xunit.Assert.DoesNotContain(model.Rows, row => ReferenceEquals(row, firstRow));
        model.Reconcile([second, first], new HashSet<Guid> { firstId, secondId }, new HashSet<string> { "A" });
        Xunit.Assert.Same(firstRow, model.FindEntry(firstId));
        Xunit.Assert.DoesNotContain(model.Rows, row => ReferenceEquals(row, firstRow));

        model.Reconcile([second, first], new HashSet<Guid> { firstId, secondId }, new HashSet<string>());
        Xunit.Assert.Contains(model.Rows, row => ReferenceEquals(row, firstRow));
    }

    private static DictionaryEntryReference Entry(Guid id, string term, int order)
        => new(id, term, $"Definition {term}", Guid.NewGuid(), Guid.NewGuid(), "Page", order);

    [Fact]
    public async Task DictionarySynchronizesAndActivatesEntriesWithoutAnOpenPanel()
    {
        var pageNodeId = Guid.NewGuid();
        var pageContentId = Guid.NewGuid();
        var blockId = Guid.NewGuid();
        var capabilities = new DictionaryCapabilities(CreateSnapshot(
            pageNodeId, pageContentId, blockId, "Theorem", "Original definition"));
        var context = new PluginContext(
            DictionaryPlugin.PluginId,
            capabilities, capabilities, capabilities, capabilities,
            capabilities, capabilities, capabilities, CancellationToken.None);
        var plugin = new DictionaryPlugin();

        await plugin.InitializeAsync(context);
        AssertSetEntries(capabilities.EditorRequests, "Theorem");

        var initialCount = capabilities.EditorRequests.Length;
        capabilities.RaiseEditorMessage(
            DictionaryEditorProtocol.EntriesRequested.Value,
            DictionaryEditorProtocol.Encode(new DictionaryEntriesRequested(pageContentId)),
            pageContentId,
            generation: 2);
        await WaitUntilAsync(() => capabilities.EditorRequests.Length > initialCount);
        AssertSetEntries(capabilities.EditorRequests, "Theorem");

        capabilities.RaiseEditorMessage(
            DictionaryEditorProtocol.DefinitionsChanged.Value,
            DictionaryEditorProtocol.Encode(new DictionaryDefinitionsChanged(
                pageContentId,
                [new DictionaryDefinitionChanged(blockId, "Lemma", "Live definition")])),
            pageContentId,
            generation: 2);
        await WaitUntilAsync(() => LastEntries(capabilities.EditorRequests).Any(entry => entry.Term == "Lemma"));

        capabilities.RaiseEditorMessage(
            DictionaryEditorProtocol.EntryActivated.Value,
            DictionaryEditorProtocol.Encode(new DictionaryEntryActivated(blockId, pageContentId)),
            pageContentId,
            generation: 2);
        await WaitUntilAsync(() => capabilities.ShownPanels.Contains("dictionary"));

        await plugin.ShutdownAsync();
        Assert.Equal(0, capabilities.DocumentSubscriberCount);
        Assert.Equal(0, capabilities.EditorSubscriberCount);
    }

    private static PluginDocumentSnapshot CreateSnapshot(
        Guid pageNodeId,
        Guid pageContentId,
        Guid blockId,
        string term,
        string definition)
    {
        var payload = PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(new
        {
            term,
            blocks = new[]
            {
                new
                {
                    type = "paragraph",
                    content = new[] { new { type = "text", text = definition } }
                }
            }
        }));
        var content = new PluginContentSnapshot(
            blockId, DictionaryPlugin.PluginId, "definition", 1, payload, [], false);
        var page = new PluginDocumentNodeSnapshot(
            pageNodeId, "Chapter / Page", PluginDocumentNodeKind.Page,
            pageContentId, [content], []);
        return new PluginDocumentSnapshot(
            Guid.NewGuid(), "Notes", 1, pageNodeId, [page], []);
    }

    private static void AssertSetEntries(
        IReadOnlyList<PluginEditorRequest> requests,
        string expectedTerm)
        => Assert.Contains(LastEntries(requests), entry => entry.Term == expectedTerm);

    private static ImmutableArray<DictionaryEditorEntry> LastEntries(
        IReadOnlyList<PluginEditorRequest> requests)
    {
        var request = requests.OfType<SendPluginEditorMessageRequest>()
            .Last(item => item.MessageType == DictionaryEditorProtocol.SetEntries.Value);
        Assert.True(DictionaryEditorProtocol.TryDecode<DictionarySetEntries>(request.Payload, out var message));
        return message!.Entries;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for Dictionary lifecycle work.");
            await Task.Delay(10);
        }
    }

    private sealed class DictionaryCapabilities(PluginDocumentSnapshot snapshot) :
        IPluginDocumentCapability,
        IPluginEditorCapability,
        IPluginAssetCapability,
        IPluginInteractionCapability,
        IPluginSettingsCapability,
        IPluginLogger,
        IPluginClock
    {
        private EventHandler<PluginDocumentChangedEventArgs>? _documentChanged;
        private EventHandler<PluginEditorMessageReceivedEventArgs>? _editorMessage;
        private readonly List<PluginEditorRequest> _editorRequests = [];
        private readonly List<string> _shownPanels = [];

        public PluginEditorRequest[] EditorRequests
        {
            get { lock (_editorRequests) return _editorRequests.ToArray(); }
        }

        public string[] ShownPanels
        {
            get { lock (_shownPanels) return _shownPanels.ToArray(); }
        }

        public int DocumentSubscriberCount { get; private set; }
        public int EditorSubscriberCount { get; private set; }
        public bool IsPageSelected => true;
        public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch;

        public event EventHandler<PluginDocumentChangedEventArgs>? Changed
        {
            add { _documentChanged += value; DocumentSubscriberCount++; }
            remove { _documentChanged -= value; DocumentSubscriberCount--; }
        }

        public event EventHandler<PluginEditorMessageReceivedEventArgs>? MessageReceived
        {
            add { _editorMessage += value; EditorSubscriberCount++; }
            remove { _editorMessage -= value; EditorSubscriberCount--; }
        }

        public ValueTask<PluginDocumentSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(snapshot);

        public ValueTask<PluginOperationResult> ExecuteAsync(
            PluginDocumentRequest request,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(PluginOperationResult.Success());

        public ValueTask<PluginOperationResult> ExecuteAsync(
            PluginEditorRequest request,
            CancellationToken cancellationToken = default)
        {
            lock (_editorRequests) _editorRequests.Add(request);
            return ValueTask.FromResult(PluginOperationResult.Success());
        }

        public void RaiseEditorMessage(string type, PluginPayload payload, Guid pageId, int generation)
            => _editorMessage?.Invoke(this, new PluginEditorMessageReceivedEventArgs(
                type, payload, DictionaryEditorProtocol.ContractVersion,
                Guid.NewGuid().ToString("N"), pageId, generation));

        public ValueTask<PluginAssetInfo?> FindAsync(Guid assetId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<PluginAssetInfo?>(null);
        public ValueTask<Stream?> OpenReadAsync(Guid assetId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<Stream?>(null);
        public ValueTask<PluginOperationResult<Guid>> ImportAsync(
            PluginAssetImportRequest request,
            CancellationToken cancellationToken = default)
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
        {
            lock (_shownPanels) _shownPanels.Add(panelId);
            return ValueTask.CompletedTask;
        }
        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(null);
        public ValueTask SetAsync(string key, string? value, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void LogError(Exception exception, string message) => throw new Xunit.Sdk.XunitException(
            $"Unexpected Dictionary error while attempting to {message}: {exception}");
    }
}
