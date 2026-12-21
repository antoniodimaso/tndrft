using tndrft.Domain.Documents;

namespace tndrft.Infrastructure.Storage;

internal sealed class LruPageCache(int capacity)
{
    private readonly int _capacity = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));
    private readonly Dictionary<Guid, LinkedListNode<(Guid Id, PageContent Page)>> _items = [];
    private readonly LinkedList<(Guid Id, PageContent Page)> _order = [];

    public int Count => _items.Count;

    public bool TryGet(Guid id, out PageContent? page)
    {
        if (!_items.TryGetValue(id, out var node))
        {
            page = null;
            return false;
        }
        _order.Remove(node);
        _order.AddFirst(node);
        page = node.Value.Page;
        return true;
    }

    public void Set(PageContent page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (_items.TryGetValue(page.Id, out var existing))
        {
            existing.Value = (page.Id, page);
            _order.Remove(existing);
            _order.AddFirst(existing);
            return;
        }
        var node = new LinkedListNode<(Guid Id, PageContent Page)>((page.Id, page));
        _order.AddFirst(node);
        _items.Add(page.Id, node);
        if (_items.Count <= _capacity) return;
        var last = _order.Last!;
        _order.RemoveLast();
        _items.Remove(last.Value.Id);
    }

    public void RemoveWhere(Func<PageContent, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        foreach (var item in _items.Values.ToArray())
        {
            if (!predicate(item.Value.Page)) continue;
            _items.Remove(item.Value.Id);
            _order.Remove(item);
        }
    }

    public void Clear() { _items.Clear(); _order.Clear(); }
}
