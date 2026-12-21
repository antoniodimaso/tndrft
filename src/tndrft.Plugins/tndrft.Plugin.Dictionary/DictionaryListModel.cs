using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace tndrft.Plugin.Dictionary;

internal abstract class DictionaryListRow(string key) : INotifyPropertyChanged
{
    public string Key { get; } = key;
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal sealed class DictionaryGroupRow(string groupKey) : DictionaryListRow($"group:{groupKey}")
{
    private int _count;
    public string GroupKey { get; } = groupKey;
    public string Label => GroupKey;
    public int Count
    {
        get => _count;
        private set { if (_count == value) return; _count = value; Changed(); }
    }

    public void Update(int count) => Count = count;
}

internal sealed class DictionaryEntryRow(DictionaryEntryReference entry)
    : DictionaryListRow($"entry:{entry.BlockId:D}")
{
    private DictionaryEntryReference _entry = entry;
    public Guid BlockId => _entry.BlockId;
    public Guid PageNodeId => _entry.PageNodeId;
    public string Term => _entry.Term;
    public string DefinitionText => _entry.DefinitionText;
    public string PageTitle => _entry.PageTitle;
    public string GroupKey => DictionaryContentIndex.GetGroupKey(Term);

    public void Update(DictionaryEntryReference entry)
    {
        if (_entry == entry) return;
        _entry = entry;
        Changed(nameof(Term));
        Changed(nameof(DefinitionText));
        Changed(nameof(PageTitle));
        Changed(nameof(GroupKey));
    }
}

internal sealed class DictionaryListModel
{
    private readonly Dictionary<string, DictionaryListRow> _cache = new(StringComparer.Ordinal);
    public ObservableCollection<DictionaryListRow> Rows { get; } = [];

    public void Reconcile(
        IReadOnlyList<DictionaryEntryReference> allEntries,
        IReadOnlySet<Guid> visibleEntryIds,
        IReadOnlySet<string> collapsedGroups)
    {
        var liveKeys = new HashSet<string>(StringComparer.Ordinal);
        var desired = new List<DictionaryListRow>();
        foreach (var group in allEntries
                     .GroupBy(entry => DictionaryContentIndex.GetGroupKey(entry.Term))
                     .OrderBy(group => group.Key == "#" ? 1 : 0)
                     .ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            var visible = group.Where(entry => visibleEntryIds.Contains(entry.BlockId)).ToArray();
            if (visible.Length == 0) continue;
            var groupKey = $"group:{group.Key}";
            var groupRow = GetOrCreate(groupKey, () => new DictionaryGroupRow(group.Key));
            ((DictionaryGroupRow)groupRow).Update(visible.Length);
            liveKeys.Add(groupKey);
            desired.Add(groupRow);
            if (collapsedGroups.Contains(group.Key)) continue;

            foreach (var entry in visible)
            {
                var entryKey = $"entry:{entry.BlockId:D}";
                var entryRow = GetOrCreate(entryKey, () => new DictionaryEntryRow(entry));
                ((DictionaryEntryRow)entryRow).Update(entry);
                liveKeys.Add(entryKey);
                desired.Add(entryRow);
            }
        }

        foreach (var entry in allEntries)
            liveKeys.Add($"entry:{entry.BlockId:D}");
        foreach (var stale in _cache.Keys.Where(key => !liveKeys.Contains(key)).ToArray())
            _cache.Remove(stale);
        Apply(desired);
    }

    public DictionaryEntryRow? FindEntry(Guid blockId)
        => _cache.TryGetValue($"entry:{blockId:D}", out var row) ? row as DictionaryEntryRow : null;

    private DictionaryListRow GetOrCreate(string key, Func<DictionaryListRow> factory)
    {
        if (_cache.TryGetValue(key, out var row)) return row;
        row = factory();
        _cache.Add(key, row);
        return row;
    }

    private void Apply(List<DictionaryListRow> desired)
    {
        for (var index = 0; index < desired.Count; index++)
        {
            if (index < Rows.Count && ReferenceEquals(Rows[index], desired[index])) continue;
            var existing = Rows.IndexOf(desired[index]);
            if (existing >= 0) Rows.Move(existing, index);
            else Rows.Insert(index, desired[index]);
        }
        while (Rows.Count > desired.Count) Rows.RemoveAt(Rows.Count - 1);
    }
}
