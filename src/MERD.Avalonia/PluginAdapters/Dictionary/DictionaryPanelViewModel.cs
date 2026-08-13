using System.Collections.ObjectModel;
using System.Text.Json;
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
        using var payload = JsonDocument.Parse(e.Payload.ToArray());
        var root = payload.RootElement;
        if (e.MessageType == "entryActivated"
            && root.TryGetProperty("blockId", out var activated)
            && Guid.TryParse(activated.GetString(), out var activatedId))
        {
            SelectedEntry = _entries.FirstOrDefault(entry => entry.BlockId == activatedId);
            _ = _context.Interactions.ShowPanelAsync("dictionary").AsTask();
            return;
        }
        if (e.MessageType != "definitionsChanged"
            || !root.TryGetProperty("pageId", out var pageValue)
            || !Guid.TryParse(pageValue.GetString(), out var pageId)) return;
        var definitions = new List<LiveDefinition>();
        if (root.TryGetProperty("definitions", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("blockId", out var idValue)
                    || !Guid.TryParse(idValue.GetString(), out var id)) continue;
                var term = item.TryGetProperty("term", out var termValue)
                    ? DictionaryContentIndex.NormalizeDisplayTerm(termValue.GetString()) : string.Empty;
                if (term.Length == 0) continue;
                var content = item.TryGetProperty("content", out var contentValue)
                    ? contentValue.GetString()?.Trim() ?? string.Empty : string.Empty;
                definitions.Add(new LiveDefinition(id, term, content));
            }
        }
        _liveDefinitions[pageId] = definitions;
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
            new SelectPluginPageRequest(entry.PageNodeId, _revision), _context.ShutdownToken);
        if (!selected.Succeeded)
        {
            await _context.Interactions.ShowInfoAsync(selected.Error ?? "The source page is unavailable.");
            return;
        }
        await _context.Editor.ExecuteAsync(new SendPluginEditorMessageRequest(
            "focusDefinition", Payload(new
            {
                blockId = entry.BlockId.ToString("D"),
                pageId = entry.PageNodeId.ToString("D")
            })), _context.ShutdownToken);
    }

    private void PublishEditorEntries()
    {
        var unique = _entries.GroupBy(entry => DictionaryContentIndex.NormalizeKey(entry.Term))
            .Select(group => group.OrderBy(entry => entry.DocumentOrder).First()).ToArray();
        var signature = string.Join('\u001E', unique.Select(entry => $"{entry.BlockId:D}\u001F{entry.Term}"));
        if (signature == _lastEditorSignature) return;
        _lastEditorSignature = signature;
        _ = _context.Editor.ExecuteAsync(new SendPluginEditorMessageRequest(
            "setEntries", Payload(new
            {
                entries = unique.Select(entry => new { blockId = entry.BlockId.ToString("D"), term = entry.Term })
            })), _context.ShutdownToken).AsTask();
    }

    private static PluginPayload Payload<T>(T value)
        => PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));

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
