using System.Collections.Immutable;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Dictionary;

/// <summary>
/// Synchronizes Dictionary with the document and active editor even when its panel is closed.
/// </summary>
internal sealed class DictionaryRuntime(PluginContext context) : IAsyncDisposable
{
    private readonly object _stateGate = new();
    private readonly object _refreshRequestGate = new();
    private readonly Dictionary<Guid, IReadOnlyList<LiveDefinition>> _liveDefinitions = [];
    private IReadOnlyList<DictionaryEntryReference> _entries = [];
    private Task? _refreshLoop;
    private CancellationToken _pendingRefreshCancellation;
    private bool _refreshRequested;
    private bool _pendingForcePublish;
    private long _refreshRequestVersion;
    private Guid _documentId;
    private Guid? _selectedBlockId;
    private string? _lastPublishedSignature;
    private bool _disposed;

    public event EventHandler? EntriesChanged;
    public event EventHandler<Guid>? EntryActivated;

    public IReadOnlyList<DictionaryEntryReference> Entries
    {
        get { lock (_stateGate) return _entries; }
    }

    public Guid? SelectedBlockId
    {
        get { lock (_stateGate) return _selectedBlockId; }
    }

    public async ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        context.Documents.Changed += OnDocumentChanged;
        context.Editor.MessageReceived += OnEditorMessageReceived;
        try
        {
            await RefreshAsync(forcePublish: true, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            context.Documents.Changed -= OnDocumentChanged;
            context.Editor.MessageReceived -= OnEditorMessageReceived;
            throw;
        }
    }

    private void OnDocumentChanged(object? sender, PluginDocumentChangedEventArgs eventArgs)
    {
        if (eventArgs.Changes.AffectsEntireDocument
            || eventArgs.Changes.AffectsStructure()
            || eventArgs.Changes.ContentIds.Count != 0
            || eventArgs.Changes.PageIds.Count != 0)
        {
            _ = RefreshSafelyAsync(forcePublish: false);
        }
    }

    private void OnEditorMessageReceived(object? sender, PluginEditorMessageReceivedEventArgs message)
    {
        if (message.ContractVersion != DictionaryEditorProtocol.ContractVersion) return;
        if (message.MessageType != DictionaryEditorProtocol.EntriesRequested.Value
            && message.MessageType != DictionaryEditorProtocol.DefinitionsChanged.Value
            && message.MessageType != DictionaryEditorProtocol.EntryActivated.Value) return;
        _ = HandleEditorMessageSafelyAsync(message);
    }

    private async Task HandleEditorMessageSafelyAsync(PluginEditorMessageReceivedEventArgs message)
    {
        try
        {
            if (_disposed) return;
            if (message.MessageType == DictionaryEditorProtocol.EntriesRequested.Value)
            {
                if (!DictionaryEditorProtocol.TryDecode<DictionaryEntriesRequested>(message.Payload, out var requested)
                    || requested is null
                    || requested.PageId != message.PageId) return;
                await PublishEditorEntriesAsync(force: true, context.ShutdownToken).ConfigureAwait(false);
                return;
            }

            if (message.MessageType == DictionaryEditorProtocol.DefinitionsChanged.Value)
            {
                if (!DictionaryEditorProtocol.TryDecode<DictionaryDefinitionsChanged>(message.Payload, out var changed)
                    || changed is null
                    || changed.PageId != message.PageId) return;
                var definitions = changed.Definitions
                    .Where(item => item.BlockId != Guid.Empty)
                    .Select(item => new LiveDefinition(
                        item.BlockId,
                        DictionaryContentIndex.NormalizeDisplayTerm(item.Term),
                        item.Content.Trim()))
                    .Where(item => item.Term.Length is > 0 and <= DictionaryContentIndex.MaxTermLength)
                    .ToArray();
                lock (_stateGate) _liveDefinitions[changed.PageId] = definitions;
                await RefreshAsync(forcePublish: false, context.ShutdownToken).ConfigureAwait(false);
                return;
            }

            if (!DictionaryEditorProtocol.TryDecode<DictionaryEntryActivated>(message.Payload, out var activated)
                || activated is null
                || activated.BlockId == Guid.Empty
                || activated.PageId != message.PageId) return;
            lock (_stateGate) _selectedBlockId = activated.BlockId;
            EntryActivated?.Invoke(this, activated.BlockId);
            await context.Interactions.ShowPanelAsync("dictionary", context.ShutdownToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.ShutdownToken.IsCancellationRequested) { return; }
        catch (Exception exception)
        {
            context.Logger.LogError(exception, "handle dictionary editor message");
        }
    }

    private async Task RefreshSafelyAsync(bool forcePublish)
    {
        try
        {
            await RefreshAsync(forcePublish, context.ShutdownToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.ShutdownToken.IsCancellationRequested) { return; }
        catch (Exception exception)
        {
            context.Logger.LogError(exception, "refresh dictionary references");
        }
    }

    private Task RefreshAsync(bool forcePublish, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_refreshRequestGate)
        {
            if (_disposed) return Task.CompletedTask;
            _refreshRequested = true;
            _pendingForcePublish |= forcePublish;
            _pendingRefreshCancellation = cancellationToken;
            _refreshRequestVersion++;
            return _refreshLoop ??= ProcessRefreshQueueAsync();
        }
    }

    private async Task ProcessRefreshQueueAsync()
    {
        try
        {
            await Task.Yield();
            while (true)
            {
                bool forcePublish;
                CancellationToken cancellationToken;
                long requestVersion;
                lock (_refreshRequestGate)
                {
                    if (!_refreshRequested) return;
                    _refreshRequested = false;
                    forcePublish = _pendingForcePublish;
                    _pendingForcePublish = false;
                    cancellationToken = _pendingRefreshCancellation;
                    requestVersion = _refreshRequestVersion;
                }

                    await RefreshCoreAsync(forcePublish, requestVersion, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_refreshRequestGate)
            {
                _refreshLoop = null;
                if (_refreshRequested && !_disposed)
                    _refreshLoop = ProcessRefreshQueueAsync();
            }
        }
    }

    private async Task RefreshCoreAsync(
        bool forcePublish,
        long requestVersion,
        CancellationToken cancellationToken)
    {
            if (_disposed) return;
            var snapshot = await context.Documents.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
            var persisted = DictionaryContentIndex.Build(snapshot);
            Dictionary<Guid, IReadOnlyList<LiveDefinition>> live;
            lock (_stateGate)
            {
                if (_documentId != Guid.Empty && _documentId != snapshot.DocumentId)
                {
                    _liveDefinitions.Clear();
                    _selectedBlockId = null;
                }
                _documentId = snapshot.DocumentId;
                live = _liveDefinitions.ToDictionary(item => item.Key, item => item.Value);
            }

            var pagesByContentId = Traverse(snapshot.Nodes)
                .Where(node => node.Kind == PluginDocumentNodeKind.Page && node.PageContentId is not null)
                .ToDictionary(node => node.PageContentId!.Value);
            var entriesByPage = persisted
                .Where(entry => entry.PageContentId is not null)
                .GroupBy(entry => entry.PageContentId!.Value)
                .ToDictionary(group => group.Key, group => group.ToDictionary(entry => entry.BlockId));
            var nextOrder = persisted.Select(entry => entry.DocumentOrder).DefaultIfEmpty(-1).Max() + 1;

            foreach (var pageDefinitions in live)
            {
                if (!pagesByContentId.TryGetValue(pageDefinitions.Key, out var page)) continue;
                var persistedPageEntries = entriesByPage.TryGetValue(pageDefinitions.Key, out var current)
                    ? current
                    : new Dictionary<Guid, DictionaryEntryReference>();
                var pageEntries = new Dictionary<Guid, DictionaryEntryReference>();
                foreach (var definition in pageDefinitions.Value)
                {
                    var order = persistedPageEntries.TryGetValue(definition.BlockId, out var existing)
                        ? existing.DocumentOrder
                        : nextOrder++;
                    pageEntries[definition.BlockId] = new DictionaryEntryReference(
                        definition.BlockId, definition.Term, definition.Content,
                        page.NodeId, page.PageContentId, page.Title, order);
                }
                entriesByPage[pageDefinitions.Key] = pageEntries;
            }

            var entries = entriesByPage.Values
                .SelectMany(page => page.Values)
                .Concat(persisted.Where(entry => entry.PageContentId is null))
                .OrderBy(entry => entry.Term, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.DocumentOrder)
                .ToArray();
            if (!IsCurrentRefresh(requestVersion)) return;
            lock (_stateGate)
            {
                _entries = entries;
                if (_selectedBlockId is not null && entries.All(entry => entry.BlockId != _selectedBlockId))
                    _selectedBlockId = null;
            }
            EntriesChanged?.Invoke(this, EventArgs.Empty);
            await PublishEditorEntriesAsync(forcePublish, cancellationToken, requestVersion).ConfigureAwait(false);
    }

    private bool IsCurrentRefresh(long requestVersion)
    {
        lock (_refreshRequestGate)
            return !_disposed && !_refreshRequested && requestVersion == _refreshRequestVersion;
    }

    private async Task PublishEditorEntriesAsync(
        bool force,
        CancellationToken cancellationToken,
        long? requestVersion = null)
    {
        DictionaryEditorEntry[] unique;
        lock (_stateGate)
        {
            unique = _entries
                .GroupBy(entry => DictionaryContentIndex.NormalizeKey(entry.Term), StringComparer.Ordinal)
                .Select(group => group.OrderBy(entry => entry.DocumentOrder).First())
                .Select(entry => new DictionaryEditorEntry(entry.BlockId, entry.Term))
                .ToArray();
        }
        var signature = string.Join('\u001E', unique.Select(entry => $"{entry.BlockId:D}\u001F{entry.Term}"));
        lock (_stateGate)
        {
            if (!force && signature == _lastPublishedSignature) return;
        }
        if (requestVersion is { } version && !IsCurrentRefresh(version)) return;
        var result = await context.Editor.ExecuteAsync(new SendPluginEditorMessageRequest(
            DictionaryEditorProtocol.SetEntries.Value,
            DictionaryEditorProtocol.Encode(new DictionarySetEntries(unique.ToImmutableArray())),
            DictionaryEditorProtocol.ContractVersion), cancellationToken).ConfigureAwait(false);
        if (result.Succeeded)
        {
            lock (_stateGate) _lastPublishedSignature = signature;
        }
        if (!result.Succeeded)
            context.Logger.Warn(result.Error ?? "Dictionary entries could not be sent to the editor.");
    }

    private static IEnumerable<PluginDocumentNodeSnapshot> Traverse(
        IEnumerable<PluginDocumentNodeSnapshot> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Traverse(node.Children)) yield return child;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        Task? refreshLoop;
        lock (_refreshRequestGate)
        {
            _disposed = true;
            _refreshRequested = false;
            refreshLoop = _refreshLoop;
        }
        context.Documents.Changed -= OnDocumentChanged;
        context.Editor.MessageReceived -= OnEditorMessageReceived;
        if (refreshLoop is not null)
        {
            try { await refreshLoop.ConfigureAwait(false); }
            catch (OperationCanceledException) when (_disposed)
            {
                return;
            }
        }
    }

    private sealed record LiveDefinition(Guid BlockId, string Term, string Content);
}
