using System.Collections.ObjectModel;
using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Plugin.Dictionary;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.PluginAdapters.Dictionary;

internal sealed partial class DictionaryPanelViewModel : ObservableObject, IDisposable
{
    private readonly PluginContext _context;
    private readonly Dictionary<Guid, IReadOnlyList<LiveDefinition>> _liveDefinitions = [];
    private DictionaryEntryViewModel[] _entries = [];
    private string? _lastEditorSignature;
    private long _revision;
    private bool _disposed;

    public DictionaryPanelViewModel(PluginContext context)
    {
        _context = context;
        SelectEntryCommand = new RelayCommand<DictionaryEntryViewModel>(entry => SelectedEntry = entry);
        OpenSourceCommand = new AsyncRelayCommand(OpenSourceAsync, () => SelectedEntry is not null);
        _context.Documents.Changed += OnDocumentChanged;
        _context.Editor.MessageReceived += OnEditorMessage;
        _ = RefreshAsync(reset: true);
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
        => _ = RefreshAsync(reset: e.Changes.AffectsEntireDocument);

    private void OnEditorMessage(object? sender, PluginEditorMessageReceivedEventArgs e)
    {
        if (e.ContractVersion == DictionaryEditorProtocol.ContractVersion
            && e.MessageType == DictionaryEditorProtocol.EntryActivated.Value
            && DictionaryEditorProtocol.TryDecode<DictionaryEntryActivated>(e.Payload, out var activated)
            && activated is not null
            && activated.BlockId != Guid.Empty
            && activated.PageId == e.PageId)
        {
            SelectedEntry = _entries.FirstOrDefault(entry => entry.BlockId == activated.BlockId);
            _ = _context.Interactions.ShowPanelAsync("dictionary").AsTask();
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
        _ = RefreshAsync();
    }

    private async Task RefreshAsync(bool reset = false)
    {
        if (_disposed) return;
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            _revision = snapshot.Revision;
            if (reset) { _liveDefinitions.Clear(); SelectedEntry = null; }
            var selected = SelectedEntry?.BlockId;
            var persisted = DictionaryContentIndex.Build(snapshot).ToList();
            var order = persisted.Count;
            foreach (var node in Traverse(snapshot.Nodes).Where(node => node.Kind == PluginDocumentNodeKind.Page))
            {
                if (node.PageContentId is not { } pageId || !_liveDefinitions.TryGetValue(pageId, out var live)) continue;
                foreach (var item in live)
                {
                    var index = persisted.FindIndex(entry => entry.BlockId == item.BlockId);
                    var replacement = new DictionaryEntryReference(
                        item.BlockId, item.Term, item.Content, node.NodeId, pageId, node.Title,
                        index >= 0 ? persisted[index].DocumentOrder : order++);
                    if (index >= 0) persisted[index] = replacement; else persisted.Add(replacement);
                }
            }
            _entries = persisted
                .Select(item => new DictionaryEntryViewModel(item))
                .OrderBy(item => item.Term, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.DocumentOrder).ToArray();
            SelectedEntry = selected is null ? null : _entries.FirstOrDefault(item => item.BlockId == selected);
            RebuildGroups();
            PublishEditorEntries();
            NotifySummary();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) { _context.Logger.LogError(exception, "refresh dictionary panel"); }
    }

    private void RebuildGroups()
    {
        var expanded = Groups.ToDictionary(group => group.Letter, group => group.IsExpanded, StringComparer.Ordinal);
        var search = SearchText.Trim();
        var visible = search.Length == 0 ? _entries : _entries.Where(entry =>
            entry.Term.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || entry.DefinitionText.Contains(search, StringComparison.CurrentCultureIgnoreCase));
        Groups.Clear();
        foreach (var group in visible.GroupBy(entry => entry.GroupKey)
                     .OrderBy(group => group.Key == "#" ? 1 : 0).ThenBy(group => group.Key))
            Groups.Add(new DictionaryLetterGroupViewModel(
                group.Key,
                group,
                expanded.TryGetValue(group.Key, out var isExpanded) ? isExpanded : true));
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private async Task OpenSourceAsync()
    {
        if (SelectedEntry is not { } entry) return;
        var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
        _revision = snapshot.Revision;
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

    private void PublishEditorEntries()
    {
        var unique = _entries.GroupBy(entry => DictionaryContentIndex.NormalizeKey(entry.Term))
            .Select(group => group.OrderBy(entry => entry.DocumentOrder).First()).ToArray();
        var signature = string.Join('\u001E', unique.Select(entry => $"{entry.BlockId:D}\u001F{entry.Term}"));
        if (signature == _lastEditorSignature) return;
        _lastEditorSignature = signature;
        _ = _context.Editor.ExecuteAsync(new SendPluginEditorMessageRequest(
            DictionaryEditorProtocol.SetEntries.Value,
            DictionaryEditorProtocol.Encode(new DictionarySetEntries(unique
                .Select(entry => new DictionaryEditorEntry(entry.BlockId, entry.Term)).ToImmutableArray())),
            DictionaryEditorProtocol.ContractVersion), _context.ShutdownToken).AsTask();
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
        _context.Documents.Changed -= OnDocumentChanged;
        _context.Editor.MessageReceived -= OnEditorMessage;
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

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ArrowGlyph));
}
