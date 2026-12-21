namespace tndrft.Avalonia.Docking;

internal static class ToolbarPreviewPlanner
{
    internal static List<T> Place<T>(
        IReadOnlyList<T> current,
        T source,
        IReadOnlyList<(T Item, double Center)> visibleWithoutSource,
        double coordinate) where T : notnull
    {
        var order = current.ToList();
        var sourceIndex = order.IndexOf(source);
        if (sourceIndex < 0)
            throw new InvalidOperationException("The dragged toolbar group is not in the preview order.");
        order.RemoveAt(sourceIndex);

        int insertion;
        var next = 0;
        while (next < visibleWithoutSource.Count && coordinate >= visibleWithoutSource[next].Center)
            next++;
        if (next < visibleWithoutSource.Count)
            insertion = order.IndexOf(visibleWithoutSource[next].Item);
        else if (visibleWithoutSource.Count > 0)
            insertion = order.IndexOf(visibleWithoutSource[^1].Item) + 1;
        else
            insertion = Math.Min(sourceIndex, order.Count);

        if (insertion < 0)
            throw new InvalidOperationException("The toolbar preview target is not in the current order.");
        order.Insert(insertion, source);
        return order;
    }
}
