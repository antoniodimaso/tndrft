namespace tndrft.Avalonia.Docking;

internal readonly record struct ToolbarPageRange(int Start, int Count);

internal static class ToolbarPagePartitioner
{
    public static IReadOnlyList<ToolbarPageRange> Partition(
        IReadOnlyList<double> groupExtents,
        double availableExtent)
    {
        ArgumentNullException.ThrowIfNull(groupExtents);
        if (!double.IsFinite(availableExtent) || availableExtent <= 0)
            throw new ArgumentOutOfRangeException(nameof(availableExtent));

        if (groupExtents.Count == 0) return [new ToolbarPageRange(0, 0)];

        var pages = new List<ToolbarPageRange>();
        var pageStart = 0;
        var pageCount = 0;
        var usedExtent = 0d;
        for (var index = 0; index < groupExtents.Count; index++)
        {
            var extent = groupExtents[index];
            if (!double.IsFinite(extent) || extent < 0)
                throw new ArgumentOutOfRangeException(nameof(groupExtents));

            if (pageCount > 0 && usedExtent + extent > availableExtent)
            {
                pages.Add(new ToolbarPageRange(pageStart, pageCount));
                pageStart = index;
                pageCount = 0;
                usedExtent = 0;
            }

            pageCount++;
            usedExtent += extent;
        }

        pages.Add(new ToolbarPageRange(pageStart, pageCount));
        return pages;
    }
}
