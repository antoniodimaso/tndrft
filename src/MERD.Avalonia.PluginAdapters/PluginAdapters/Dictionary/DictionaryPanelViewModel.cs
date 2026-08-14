using System.Collections.ObjectModel;
using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Avalonia.PluginAdapters.PluginAdapters;
using MERD.Plugin.Dictionary;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.PluginAdapters.Dictionary;

internal sealed partial class DictionaryPanelViewModel : ObservableObject, IDisposable
{
    private const string ExpansionSettingsKey = "dictionary-groups-v1";
    private readonly PluginContext _context;
    private readonly PluginPanelStateWriter _stateWriter;
    private readonly Dictionary<Guid, IReadOnlyList<LiveDefinition>> _liveDefinitions = [];
    private readonly Dictionary<Guid, IReadOnlyList<DictionaryEntryReference>> _entriesByPage = [];
    private readonly Dictionary<Guid, PluginDocumentNodeSnapshot> _pagesByContentId = [];
    private readonly Dictionary<Guid, HashSet<string>> _collapsedGroupsByDocument = [];
    private readonly object _refreshGate = new();
    private CancellationTokenSource? _refreshCancellation;
    private DictionaryEntryViewModel[] _entries = [];
    private string? _lastEditorSignature;
    private Guid _activeDocumentId;
    private Guid _groupsDocumentId;
    private long _refreshGeneration;
    private bool _stateLoaded;
    private bool _disposed;

    public DictionaryPanelViewModel(PluginContext context)
    {
        _context = context;
        _stateWriter = new PluginPanelStateWriter(
            context.Settings, context.Logger, ExpansionSettingsKey, context.ShutdownToken);
        SelectEntryCommand = new RelayCommand<DictionaryEntryViewModel>(entry => SelectedEntry = entry);
        OpenSourceCommand = new AsyncRelayCommand(OpenSourceAsync, () => SelectedEntry is not null);
        _context.Documents.Changed += OnDocumentChanged;
        _context.Editor.MessageReceived += OnEditorMessage;
        _ = InitializeAsync();
    }

    public ObservableCollection<DictionaryLetterGroupViewModel> Groups { get; } = [];
    public IRelayCommand<DictionaryEntryViewModel> SelectEntryCommand { get; }
    public IAsyncRelayCommand OpenSourceCommand { get; }
    [ObservableProperty] private DictionaryEntryViewModel? _selectedEntry;
    [ObservableProperty] private string _searchText = string.Empty;
    public bool HasEntries => _entries.Length != 0;
    public bool HasMatches => Groups.Count != 0;
    public bool HasSelection => SelectedEntry is not null;
    public string EntryCountLabel => _entries.Length == 1 ? "1 entry" : $"{_entries.Length} entries";
    public string EmptyMessage => HasEntries ? "No matches." : "Add entries from Insert.";

    private void OnDocumentChanged(object? sender, PluginDocumentChangedEventArgs e)
    {
        if (e.Changes.AffectsEntireDocument || e.Changes.StructureChanged)
        {
            _ = RefreshAsync(reset: e.Changes.AffectsEntireDocument);
            return;
        }

        var affectedPages = _entriesByPage
            .Where(item => item.Value.Any(entry => e.Changes.ContentIds.Contains(entry.BlockId)))
            .Select(item => item.Key)
            .ToArray();
        if (affectedPages.Length != 0) _ = RefreshPagesAsync(affectedPages);
    }

    private void OnEditorMessage(object? sender, PluginEditorMessageReceivedEventArgs e)
        => _ = HandleEditorMessageAsync(e);

    private async Task InitializeAsync()
    {
        await LoadExpansionAsync();
        await RefreshAsync(reset: true);
    }

    private async Task LoadExpansionAsync()
    {
        try
        {
            var json = await _context.Settings.GetAsync(ExpansionSettingsKey, _context.ShutdownToken);
            if (!string.IsNullOrWhiteSpace(json))
            {
                var stored = System.Text.Json.JsonSerializer.Deserialize<Dictionary<Guid, string[]>>(json) ?? [];
                foreach (var item in stored.Where(item => item.Key != Guid.Empty).Take(100))
                {
                    _collapsedGroupsByDocument[item.Key] = item.Value
                        .Where(letter => !string.IsNullOrWhiteSpace(letter))
                        .Take(256)
                        .ToHashSet(StringComparer.Ordinal);
                }
            }
        }
        catch (OperationCanceledException) when (_context.ShutdownToken.IsCancellationRequested) { }
        catch (Exception exception) { _context.Logger.LogError(exception, "load dictionary state"); }
        finally
        {
            _stateLoaded = true;
        }
    }

    private async Task HandleEditorMessageAsync(PluginEditorMessageReceivedEventArgs e)
    {
        try
        {
            if (e.ContractVersion == DictionaryEditorProtocol.ContractVersion
                && e.MessageType == DictionaryEditorProtocol.EntryActivated.Value
                && DictionaryEditorProtocol.TryDecode<DictionaryEntryActivated>(e.Payload, out var activated)
                && activated is not null
                && activated.BlockId != Guid.Empty
                && activated.PageId == e.PageId)
            {
                SelectedEntry = _entries.FirstOrDefault(entry => entry.BlockId == activated.BlockId);
                await _context.Interactions.ShowPanelAsync("dictionary", _context.ShutdownToken);
                return;
            }
            if (e.ContractVersion != DictionaryEditorProtocol.ContractVersion
                || e.MessageType != DictionaryEditorProtocol.DefinitionsChanged.Value
                || !DictionaryEditorProtocol.TryDecode<DictionaryDefinitionsChanged>(e.Payload, out var changed)
                || changed is null
                || changed.PageId != e.PageId) return;
            var definitions = new List<LiveDefinition>();
            foreach (var item in changed.Definitions)
            {
                if (item.BlockId == Guid.Empty) continue;
                var term = DictionaryContentIndex.NormalizeDisplayTerm(item.Term);
                if (term.Length == 0) continue;
                definitions.Add(new LiveDefinition(item.BlockId, term, item.Content.Trim()));
            }
            _liveDefinitions[changed.PageId] = definitions;
            await RefreshAsync();
        }
        catch (OperationCanceledException) when (_context.ShutdownToken.IsCancellationRequested) { }
        catch (Exception exception) { _context.Logger.LogError(exception, "handle dictionary editor message"); }
    }

    private async Task RefreshAsync(bool reset = false)
    {
        CancellationTokenSource refreshCancellation;
        var generation = Interlocked.Increment(ref _refreshGeneration);
        lock (_refreshGate)
        {
            _refreshCancellation?.Cancel();
            refreshCancellation = CancellationTokenSource.CreateLinkedTokenSource(_context.ShutdownToken);
            _refreshCancellation = refreshCancellation;
        }
        try
        {
            if (_disposed) return;
            var snapshot = await _context.Documents.GetSnapshotAsync(refreshCancellation.Token);
            if (generation != Volatile.Read(ref _refreshGeneration) || _disposed) return;
            if (reset) { _liveDefinitions.Clear(); SelectedEntry = null; }
            var selected = SelectedEntry?.BlockId;
            _activeDocumentId = snapshot.DocumentId;
            _entriesByPage.Clear();
            _pagesByContentId.Clear();
            foreach (var node in Traverse(snapshot.Nodes).Where(node => node.Kind == PluginDocumentNodeKind.Page))
            {
                if (node.PageContentId is { } pageId) _pagesByContentId[pageId] = node;
            }
            _entriesByPage.Clear();
            var order = 0;
            foreach (var page in _pagesByContentId.Values)
            {
                if (page.PageContentId is not { } pageId) continue;
                var entries = DictionaryContentIndex.BuildPage(page, order);
                order += entries.Count;
                _entriesByPage[pageId] = entries;
            }
            ReplaceLiveDefinitions();
            RebuildEntries(selected);
            if (generation != Volatile.Read(ref _refreshGeneration) || _disposed) return;
            RebuildGroups();
            await PublishEditorEntriesAsync(refreshCancellation.Token);
            NotifySummary();
        }
        catch (OperationCanceledException) when (refreshCancellation.IsCancellationRequested) { }
        catch (Exception exception) { _context.Logger.LogError(exception, "refresh dictionary panel"); }
        finally
        {
            lock (_refreshGate)
            {
                if (ReferenceEquals(_refreshCancellation, refreshCancellation)) _refreshCancellation = null;
            }
            refreshCancellation.Dispose();
        }
    }

    private async Task RefreshPagesAsync(Guid[] pageIds)
    {
        if (_disposed || pageIds.Length == 0) return;
        CancellationTokenSource refreshCancellation;
        var generation = Interlocked.Increment(ref _refreshGeneration);
        lock (_refreshGate)
        {
            _refreshCancellation?.Cancel();
            refreshCancellation = CancellationTokenSource.CreateLinkedTokenSource(_context.ShutdownToken);
            _refreshCancellation = refreshCancellation;
        }
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(refreshCancellation.Token);
            if (snapshot.DocumentId != _activeDocumentId || generation != Volatile.Read(ref _refreshGeneration) || _disposed)
                return;
            foreach (var page in Traverse(snapshot.Nodes).Where(node =>
                         node.Kind == PluginDocumentNodeKind.Page
                         && node.PageContentId is { } pageId
                         && pageIds.Contains(pageId)))
            {
                if (page.PageContentId is not { } pageId) continue;
                _pagesByContentId[pageId] = page;
                var order = _entriesByPage.TryGetValue(pageId, out var existing)
                    ? existing.Select(entry => entry.DocumentOrder).DefaultIfEmpty(0).Min()
                    : _entriesByPage.Values.SelectMany(value => value)
                        .Select(entry => entry.DocumentOrder).DefaultIfEmpty(0).Max() + 1;
                _entriesByPage[pageId] = DictionaryContentIndex.BuildPage(page, order);
            }
            ReplaceLiveDefinitions(pageIds);
            var selected = SelectedEntry?.BlockId;
            RebuildEntries(selected);
            RebuildGroups();
            await PublishEditorEntriesAsync(refreshCancellation.Token);
            NotifySummary();
        }
        catch (OperationCanceledException) when (refreshCancellation.IsCancellationRequested) { }
        catch (Exception exception) { _context.Logger.LogError(exception, "refresh changed dictionary pages"); }
        finally
        {
            lock (_refreshGate)
            {
                if (ReferenceEquals(_refreshCancellation, refreshCancellation)) _refreshCancellation = null;
            }
            refreshCancellation.Dispose();
        }
    }

    private void ReplaceLiveDefinitions(IEnumerable<Guid>? pageFilter = null)
    {
        var filter = pageFilter is null ? null : pageFilter.ToHashSet();
        foreach (var item in _liveDefinitions)
        {
            if (filter is not null && !filter.Contains(item.Key)) continue;
            if (!_pagesByContentId.TryGetValue(item.Key, out var page)) continue;
            var existing = _entriesByPage.TryGetValue(item.Key, out var current)
                ? current.ToDictionary(entry => entry.BlockId) : [];
            var order = existing.Count == 0
                ? _entriesByPage.Values.SelectMany(value => value).Select(entry => entry.DocumentOrder).DefaultIfEmpty(-1).Max() + 1
                : existing.Values.Max(entry => entry.DocumentOrder) + 1;
            _entriesByPage[item.Key] = item.Value.Select(live =>
            {
                var replacement = new DictionaryEntryReference(
                    live.BlockId, live.Term, live.Content, page.NodeId, item.Key, page.Title,
                    existing.TryGetValue(live.BlockId, out var persisted) ? persisted.DocumentOrder : order++);
                return replacement;
            }).ToArray();
        }
    }

    private void RebuildEntries(Guid? selectedBlockId)
    {
        _entries = _entriesByPage.Values.SelectMany(entries => entries)
            .Select(item => new DictionaryEntryViewModel(item))
            .OrderBy(item => item.Term, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.DocumentOrder).ToArray();
        SelectedEntry = selectedBlockId is null
            ? null
            : _entries.FirstOrDefault(item => item.BlockId == selectedBlockId);
    }

    private void RebuildGroups()
    {
        var expanded = _groupsDocumentId == _activeDocumentId
            ? Groups.ToDictionary(group => group.Letter, group => group.IsExpanded, StringComparer.Ordinal)
            : new Dictionary<string, bool>(StringComparer.Ordinal);
        var collapsed = _collapsedGroupsByDocument.TryGetValue(_activeDocumentId, out var stored)
            ? stored : [];
        var search = SearchText.Trim();
        var visible = search.Length == 0 ? _entries : _entries.Where(entry =>
            entry.Term.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || entry.DefinitionText.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        Groups.Clear();
        foreach (var group in visible.GroupBy(entry => entry.GroupKey)
                     .OrderBy(group => group.Key == "#" ? 1 : 0).ThenBy(group => group.Key))
        {
            Groups.Add(new DictionaryLetterGroupViewModel(
                group.Key,
                group,
                _stateLoaded && !expanded.ContainsKey(group.Key)
                    ? !collapsed.Contains(group.Key)
                    : expanded.TryGetValue(group.Key, out var isExpanded) ? isExpanded : true));
            Groups[^1].ExpansionChanged += OnGroupExpansionChanged;
        }
        _groupsDocumentId = _activeDocumentId;
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private async Task OpenSourceAsync()
    {
        if (SelectedEntry is not { } entry) return;
        var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
        var selected = await _context.Documents.ExecuteAsync(
            new SelectPluginPageRequest(entry.PageNodeId), _context.ShutdownToken);
        if (!selected.Succeeded)
        {
            await _context.Interactions.ShowInfoAsync(selected.Error ?? "The source page is unavailable.");
            return;
        }
        if (entry.PageContentId is not { } pageContentId) return;
        await _context.Editor.ExecuteAsync(new SendPluginEditorMessageRequest(
            DictionaryEditorProtocol.FocusDefinition.Value,
            DictionaryEditorProtocol.Encode(new DictionaryFocusDefinition(entry.BlockId, pageContentId)),
            DictionaryEditorProtocol.ContractVersion), _context.ShutdownToken);
    }

    private async Task PublishEditorEntriesAsync(CancellationToken cancellationToken)
    {
        var unique = _entries.GroupBy(entry => DictionaryContentIndex.NormalizeKey(entry.Term))
            .Select(group => group.OrderBy(entry => entry.DocumentOrder).First()).ToArray();
        var signature = string.Join('\u001E', unique.Select(entry => $"{entry.BlockId:D}\u001F{entry.Term}"));
        if (signature == _lastEditorSignature) return;
        _lastEditorSignature = signature;
        await _context.Editor.ExecuteAsync(new SendPluginEditorMessageRequest(
            DictionaryEditorProtocol.SetEntries.Value,
            DictionaryEditorProtocol.Encode(new DictionarySetEntries(unique
                .Select(entry => new DictionaryEditorEntry(entry.BlockId, entry.Term)).ToImmutableArray())),
            DictionaryEditorProtocol.ContractVersion), cancellationToken);
    }

    private void OnGroupExpansionChanged(object? sender, bool isExpanded)
    {
        if (sender is not DictionaryLetterGroupViewModel group || _activeDocumentId == Guid.Empty) return;
        var collapsed = _collapsedGroupsByDocument.TryGetValue(_activeDocumentId, out var existing)
            ? existing : _collapsedGroupsByDocument[_activeDocumentId] = new HashSet<string>(StringComparer.Ordinal);
        if (isExpanded) collapsed.Remove(group.Letter); else collapsed.Add(group.Letter);
        _stateWriter.Schedule(System.Text.Json.JsonSerializer.Serialize(
            _collapsedGroupsByDocument.Where(item => item.Value.Count > 0)
                .OrderBy(item => item.Key).Take(100)
                .ToDictionary(item => item.Key, item => item.Value.Order().Take(256).ToArray())));
    }

    private static IEnumerable<PluginDocumentNodeSnapshot> Traverse(IEnumerable<PluginDocumentNodeSnapshot> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Traverse(node.Children)) yield return child;
        }
    }

    partial void OnSelectedEntryChanged(DictionaryEntryViewModel? value)
    {
        foreach (var entry in _entries) entry.IsSelected = ReferenceEquals(entry, value);
        OnPropertyChanged(nameof(HasSelection));
        OpenSourceCommand.NotifyCanExecuteChanged();
    }
    partial void OnSearchTextChanged(string value) => RebuildGroups();
    private void NotifySummary()
    {
        OnPropertyChanged(nameof(HasEntries)); OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(HasSelection)); OnPropertyChanged(nameof(EntryCountLabel));
        OnPropertyChanged(nameof(EmptyMessage)); OpenSourceCommand.NotifyCanExecuteChanged();
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_refreshGate)
        {
            _refreshCancellation?.Cancel();
            _refreshCancellation = null;
        }
        _context.Documents.Changed -= OnDocumentChanged;
        _context.Editor.MessageReceived -= OnEditorMessage;
        foreach (var group in Groups) group.ExpansionChanged -= OnGroupExpansionChanged;
    }

    public async Task FlushStateAsync(CancellationToken cancellationToken = default)
    {
        await _stateWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
    private sealed record LiveDefinition(Guid BlockId, string Term, string Content);
}

internal sealed partial class DictionaryEntryViewModel(DictionaryEntryReference entry) : ObservableObject
{
    public Guid BlockId => entry.BlockId;
    public string Term => entry.Term;
    public string DefinitionText => entry.DefinitionText;
    public string DisplayContent => string.IsNullOrWhiteSpace(DefinitionText) ? "No definition text yet." : DefinitionText;
    public Guid PageNodeId => entry.PageNodeId;
    public Guid? PageContentId => entry.PageContentId;
    public string SourceLabel => $"Defined in: {entry.PageTitle}";
    public int DocumentOrder => entry.DocumentOrder;
    public string GroupKey => DictionaryContentIndex.GetGroupKey(Term);
    [ObservableProperty] private bool _isSelected;
}

internal sealed partial class DictionaryLetterGroupViewModel(
    string letter, IEnumerable<DictionaryEntryViewModel> entries, bool isExpanded = true) : ObservableObject
{
    public string Letter { get; } = letter;
    public IReadOnlyList<DictionaryEntryViewModel> Entries { get; } = entries.ToArray();
    public int EntryCount => Entries.Count;
    public string EntryCountLabel => $"({EntryCount})";
    public string ArrowGlyph => IsExpanded ? "⌄" : "›";
    [ObservableProperty] private bool _isExpanded = isExpanded;

    public event EventHandler<bool>? ExpansionChanged;

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ArrowGlyph));
        ExpansionChanged?.Invoke(this, value);
    }
}
