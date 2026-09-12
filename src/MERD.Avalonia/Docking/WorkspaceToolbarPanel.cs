using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace MERD.Avalonia.Docking;

public sealed class WorkspaceToolbarPanel : Border, IDisposable
{
    private const int PageHoverDelayMilliseconds = 450;
    private readonly Grid _layout;
    private readonly StackPanel _groupSurface;
    private readonly Border _pager;
    private readonly Button _previousPage;
    private readonly Button _nextPage;
    private readonly TextBlock _pageIndicator;
    private readonly List<ToolbarCommandGroup> _coreGroups = [];
    private readonly List<ToolbarCommandGroup> _pluginGroups = [];
    private readonly List<ToolbarCommandGroup> _orderedGroups = [];
    private readonly List<IReadOnlyList<ToolbarCommandGroup>> _pages = [];
    private readonly DispatcherTimer _pageHoverTimer;
    private IReadOnlyList<string> _preferredOrder = [];
    private int _currentPage;
    private int _pendingPageOffset;
    private bool _initialized;
    private bool _isReorderingEnabled = true;
    private bool _disposed;

    public WorkspaceToolbarPanel()
    {
        _groupSurface = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Classes = { "toolbar-group-surface" }
        };
        _previousPage = CreatePageButton(
            ToolbarPresentationText.PreviousGlyph,
            ToolbarPresentationText.PreviousPageAccessibleName,
            -1);
        _nextPage = CreatePageButton(
            ToolbarPresentationText.NextGlyph,
            ToolbarPresentationText.NextPageAccessibleName,
            1);
        _pageIndicator = new TextBlock
        {
            Classes = { "toolbar-page-indicator" },
            VerticalAlignment = VerticalAlignment.Center
        };
        var pagerContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Classes = { "toolbar-pager-content" }
        };
        pagerContent.Children.Add(_previousPage);
        pagerContent.Children.Add(_pageIndicator);
        pagerContent.Children.Add(_nextPage);
        _pager = new Border
        {
            Classes = { "toolbar-pager" },
            Child = pagerContent,
            IsVisible = false
        };
        _layout = new Grid { RowDefinitions = RowDefinitions.Parse("*,Auto") };
        _layout.Children.Add(_groupSurface);
        Grid.SetRow(_pager, 1);
        _layout.Children.Add(_pager);
        _pageHoverTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(PageHoverDelayMilliseconds)
        };
        _pageHoverTimer.Tick += OnPageHoverTimerTick;
        SizeChanged += (_, _) => RebuildPages(preserveAnchor: true);
    }

    public Orientation Orientation { get; private set; } = Orientation.Horizontal;
    public IReadOnlyList<string> OrderedGroupIds => _orderedGroups.Select(group => group.GroupId).ToArray();
    public int CurrentPage => _currentPage;
    public int PageCount => _pages.Count;
    public bool IsReorderingEnabled
    {
        get => _isReorderingEnabled;
        set
        {
            if (_isReorderingEnabled == value) return;
            _isReorderingEnabled = value;
            UpdateMoveAvailability();
        }
    }

    public event EventHandler<ToolbarOrderChangedEventArgs>? OrderChanged;

    public void InitializeCoreGroups(IEnumerable<ToolbarCommandGroup> groups)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized) throw new InvalidOperationException("Toolbar groups have already been initialized.");
        ArgumentNullException.ThrowIfNull(groups);
        var initialContainer = Child as Panel
            ?? throw new InvalidOperationException("The toolbar initial group container is unavailable.");
        var materialized = groups.ToArray();
        if (materialized.Length == 0 || materialized.Any(group => !initialContainer.Children.Contains(group)))
            throw new InvalidOperationException("The toolbar core group set is invalid.");
        foreach (var group in materialized) initialContainer.Children.Remove(group);
        Child = _layout;
        _coreGroups.AddRange(materialized);
        _initialized = true;
        RecomposeGroups();
    }

    public void SetPluginGroups(IEnumerable<ToolbarCommandGroup> groups)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized) throw new InvalidOperationException("Toolbar core groups are not initialized.");
        ArgumentNullException.ThrowIfNull(groups);
        foreach (var group in _pluginGroups) DetachGroup(group);
        _pluginGroups.Clear();
        _pluginGroups.AddRange(groups.OrderBy(group => group.GroupId, StringComparer.Ordinal));
        RecomposeGroups();
    }

    public void ApplyPreferredOrder(IReadOnlyList<string> groupIds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(groupIds);
        if (groupIds.Count != groupIds.Distinct(StringComparer.Ordinal).Count())
            throw new InvalidDataException("Toolbar order contains duplicate group identifiers.");
        _preferredOrder = groupIds.ToArray();
        RecomposeGroups();
    }

    public void ApplyPlacement(WorkspaceDockPlacement placement)
    {
        var orientation = placement is WorkspaceDockPlacement.Left or WorkspaceDockPlacement.Right
            ? Orientation.Vertical
            : Orientation.Horizontal;
        if (Orientation == orientation) return;
        Orientation = orientation;
        Classes.Set("vertical", orientation == Orientation.Vertical);
        _groupSurface.Orientation = orientation;
        _currentPage = 0;
        RebuildPages(preserveAnchor: false);
    }

    public void ResetOrder()
    {
        var previousOrder = OrderedGroupIds;
        _preferredOrder = [];
        RecomposeGroups();
        OrderChanged?.Invoke(this, new ToolbarOrderChangedEventArgs(previousOrder, OrderedGroupIds));
    }

    private void RecomposeGroups()
    {
        var all = _coreGroups.Concat(_pluginGroups).ToDictionary(group => group.GroupId, StringComparer.Ordinal);
        if (all.Count != _coreGroups.Count + _pluginGroups.Count)
            throw new InvalidOperationException("Toolbar group identifiers must be unique.");
        var composed = new List<ToolbarCommandGroup>(all.Count);
        foreach (var id in _preferredOrder)
        {
            if (all.Remove(id, out var group)) composed.Add(group);
        }
        composed.AddRange(_coreGroups.Where(group => all.Remove(group.GroupId)));
        composed.AddRange(_pluginGroups.Where(group => all.Remove(group.GroupId)));

        var desired = composed.ToHashSet();
        foreach (var child in _groupSurface.Children.OfType<ToolbarCommandGroup>().ToArray())
        {
            if (!desired.Contains(child)) DetachGroup(child);
        }
        _orderedGroups.Clear();
        _orderedGroups.AddRange(composed);
        for (var index = 0; index < _orderedGroups.Count; index++)
        {
            var group = _orderedGroups[index];
            group.InitializeChrome();
            AttachGroup(group);
            var currentIndex = _groupSurface.Children.IndexOf(group);
            if (currentIndex < 0) _groupSurface.Children.Insert(index, group);
            else if (currentIndex != index) _groupSurface.Children.Move(currentIndex, index);
        }
        UpdateMoveAvailability();
        RebuildPages(preserveAnchor: true);
    }

    private void RebuildPages(bool preserveAnchor)
    {
        if (!_initialized || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var currentPageGroups = preserveAnchor && _currentPage >= 0 && _currentPage < _pages.Count
            ? _pages[_currentPage]
            : null;
        var anchor = currentPageGroups is { Count: > 0 }
            ? currentPageGroups[0].GroupId
            : null;
        var surfaceMargin = _groupSurface.Margin;
        var availableMainAxis = Orientation == Orientation.Horizontal
            ? Bounds.Width - surfaceMargin.Left - surfaceMargin.Right
            : Bounds.Height - surfaceMargin.Top - surfaceMargin.Bottom;
        var availableCrossAxis = Orientation == Orientation.Horizontal
            ? Bounds.Height - surfaceMargin.Top - surfaceMargin.Bottom
            : Bounds.Width - surfaceMargin.Left - surfaceMargin.Right;
        if (availableMainAxis <= 0) return;
        foreach (var group in _orderedGroups)
        {
            group.ApplyOrientation(Orientation, availableCrossAxis);
            group.Measure(Orientation == Orientation.Horizontal
                ? new Size(double.PositiveInfinity, Math.Max(availableCrossAxis, 1))
                : new Size(Math.Max(availableCrossAxis, 1), double.PositiveInfinity));
        }

        var extents = _orderedGroups
            .Select(group => Orientation == Orientation.Horizontal
                ? group.DesiredSize.Width
                : group.DesiredSize.Height)
            .ToArray();
        var ranges = ToolbarPagePartitioner.Partition(extents, availableMainAxis);
        _pages.Clear();
        _pages.AddRange(ranges.Select(range => (IReadOnlyList<ToolbarCommandGroup>)
            _orderedGroups.GetRange(range.Start, range.Count)));

        if (anchor is not null)
        {
            var anchorPage = _pages.FindIndex(items => items.Any(group => group.GroupId == anchor));
            if (anchorPage >= 0) _currentPage = anchorPage;
        }
        _currentPage = Math.Clamp(_currentPage, 0, _pages.Count - 1);
        ShowCurrentPage();
    }

    private void ShowCurrentPage()
    {
        var visible = _pages[_currentPage].Select(group => group.GroupId).ToHashSet(StringComparer.Ordinal);
        foreach (var group in _orderedGroups) group.IsVisible = visible.Contains(group.GroupId);
        _pager.IsVisible = _pages.Count > 1;
        _pageIndicator.Text = $"{_currentPage + 1} / {_pages.Count}";
        _previousPage.IsEnabled = _currentPage > 0;
        _nextPage.IsEnabled = _currentPage + 1 < _pages.Count;
    }

    private Button CreatePageButton(string content, string accessibleName, int offset)
    {
        var button = new Button { Content = content, Classes = { "toolbar-page-button" } };
        AutomationProperties.SetName(button, accessibleName);
        ToolTip.SetTip(button, accessibleName);
        button.Click += (_, _) => ChangePage(offset);
        DragDrop.SetAllowDrop(button, true);
        DragDrop.AddDragOverHandler(button, (_, args) => OnPagerDragOver(args, offset));
        DragDrop.AddDragLeaveHandler(button, (_, _) => StopPageHover());
        DragDrop.AddDropHandler(button, (_, _) => StopPageHover());
        return button;
    }

    private void ChangePage(int offset)
    {
        var target = Math.Clamp(_currentPage + offset, 0, _pages.Count - 1);
        if (target == _currentPage) return;
        _currentPage = target;
        ShowCurrentPage();
    }

    private void AttachGroup(ToolbarCommandGroup group)
    {
        group.DragRequested -= OnGroupDragRequested;
        group.MoveRequested -= OnGroupMoveRequested;
        group.DragRequested += OnGroupDragRequested;
        group.MoveRequested += OnGroupMoveRequested;
        DragDrop.SetAllowDrop(group, true);
        DragDrop.RemoveDragOverHandler(group, OnGroupDragOver);
        DragDrop.RemoveDragLeaveHandler(group, OnGroupDragLeave);
        DragDrop.RemoveDropHandler(group, OnGroupDrop);
        DragDrop.AddDragOverHandler(group, OnGroupDragOver);
        DragDrop.AddDragLeaveHandler(group, OnGroupDragLeave);
        DragDrop.AddDropHandler(group, OnGroupDrop);
    }

    private void DetachGroup(ToolbarCommandGroup group)
    {
        group.DragRequested -= OnGroupDragRequested;
        group.MoveRequested -= OnGroupMoveRequested;
        DragDrop.RemoveDragOverHandler(group, OnGroupDragOver);
        DragDrop.RemoveDragLeaveHandler(group, OnGroupDragLeave);
        DragDrop.RemoveDropHandler(group, OnGroupDrop);
        _groupSurface.Children.Remove(group);
    }

    private async void OnGroupDragRequested(object? sender, PointerPressedEventArgs args)
    {
        if (!_isReorderingEnabled
            || sender is not ToolbarCommandGroup group
            || !args.GetCurrentPoint(group).Properties.IsLeftButtonPressed)
            return;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText(group.GroupId));
        try
        {
            await DragDrop.DoDragDropAsync(args, transfer, DragDropEffects.Move);
        }
        finally
        {
            group.CompleteDrag();
            ClearDropIndicators();
            StopPageHover();
        }
    }

    private static void OnGroupDragLeave(object? sender, RoutedEventArgs args)
    {
        if (sender is ToolbarCommandGroup group) ClearDropIndicator(group);
    }

    private void OnGroupDragOver(object? sender, DragEventArgs args)
    {
        if (!_isReorderingEnabled
            || sender is not ToolbarCommandGroup target
            || args.DataTransfer.TryGetText() is not string sourceId
            || sourceId == target.GroupId)
            return;
        args.DragEffects = DragDropEffects.Move;
        args.Handled = true;
        var before = IsBeforeHalf(target, args.GetPosition(target));
        target.SetDropIndicator(before, Orientation);
    }

    private void OnGroupDrop(object? sender, DragEventArgs args)
    {
        if (!_isReorderingEnabled
            || sender is not ToolbarCommandGroup target
            || args.DataTransfer.TryGetText() is not string sourceId
            || sourceId == target.GroupId)
            return;
        var targetIndex = _orderedGroups.IndexOf(target);
        if (!IsBeforeHalf(target, args.GetPosition(target))) targetIndex++;
        ClearDropIndicators();
        Reorder(sourceId, targetIndex);
        args.Handled = true;
    }

    private void OnGroupMoveRequested(object? sender, int offset)
    {
        if (!_isReorderingEnabled || sender is not ToolbarCommandGroup group) return;
        var current = _orderedGroups.IndexOf(group);
        Reorder(group.GroupId, current + offset + (offset > 0 ? 1 : 0));
    }

    private void Reorder(string sourceId, int insertionIndex)
    {
        var source = _orderedGroups.FindIndex(group => group.GroupId == sourceId);
        if (source < 0) return;
        var previousOrder = CreateCompleteOrder();
        var group = _orderedGroups[source];
        var activeWithoutSource = _orderedGroups
            .Where(candidate => !ReferenceEquals(candidate, group))
            .Select(candidate => candidate.GroupId)
            .ToArray();
        if (source < insertionIndex) insertionIndex--;
        insertionIndex = Math.Clamp(insertionIndex, 0, activeWithoutSource.Length);

        var completeOrder = previousOrder.ToList();
        completeOrder.Remove(sourceId);
        int globalInsertionIndex;
        if (insertionIndex < activeWithoutSource.Length)
        {
            globalInsertionIndex = completeOrder.IndexOf(activeWithoutSource[insertionIndex]);
        }
        else if (activeWithoutSource.Length > 0)
        {
            globalInsertionIndex = completeOrder.IndexOf(activeWithoutSource[^1]) + 1;
        }
        else
        {
            globalInsertionIndex = completeOrder.Count;
        }
        completeOrder.Insert(globalInsertionIndex, sourceId);
        _preferredOrder = completeOrder;
        RecomposeGroups();
        var page = _pages.FindIndex(items => items.Contains(group));
        if (page >= 0) _currentPage = page;
        ShowCurrentPage();
        var newOrder = CreateCompleteOrder();
        if (!previousOrder.SequenceEqual(newOrder, StringComparer.Ordinal))
            OrderChanged?.Invoke(this, new ToolbarOrderChangedEventArgs(previousOrder, newOrder));
    }

    private void UpdateMoveAvailability()
    {
        for (var index = 0; index < _orderedGroups.Count; index++)
        {
            _orderedGroups[index].UpdateMoveAvailability(
                index > 0,
                index + 1 < _orderedGroups.Count);
            _orderedGroups[index].SetReorderingEnabled(_isReorderingEnabled);
        }
    }

    private List<string> CreateCompleteOrder()
    {
        var active = OrderedGroupIds;
        var result = _preferredOrder.Distinct(StringComparer.Ordinal).ToList();
        result.AddRange(active.Where(id => !result.Contains(id, StringComparer.Ordinal)));
        return result;
    }

    private static bool IsBeforeHalf(Control target, Point position)
        => target.Parent is StackPanel { Orientation: Orientation.Vertical }
            ? position.Y < target.Bounds.Height / 2
            : position.X < target.Bounds.Width / 2;

    private void OnPagerDragOver(DragEventArgs args, int offset)
    {
        if (args.DataTransfer.TryGetText() is null) return;
        args.DragEffects = DragDropEffects.Move;
        args.Handled = true;
        if (_pendingPageOffset == offset && _pageHoverTimer.IsEnabled) return;
        _pendingPageOffset = offset;
        _pageHoverTimer.Stop();
        _pageHoverTimer.Start();
    }

    private void OnPageHoverTimerTick(object? sender, EventArgs args)
    {
        _pageHoverTimer.Stop();
        ChangePage(_pendingPageOffset);
    }

    private void StopPageHover()
    {
        _pageHoverTimer.Stop();
        _pendingPageOffset = 0;
    }

    private void ClearDropIndicators()
    {
        foreach (var group in _orderedGroups) ClearDropIndicator(group);
    }

    private static void ClearDropIndicator(ToolbarCommandGroup group)
    {
        group.SetDropIndicator(null, Orientation.Horizontal);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pageHoverTimer.Stop();
        _pageHoverTimer.Tick -= OnPageHoverTimerTick;
        foreach (var group in _orderedGroups.ToArray()) DetachGroup(group);
        GC.SuppressFinalize(this);
    }
}

public sealed class ToolbarOrderChangedEventArgs(
    IReadOnlyList<string> previousOrder,
    IReadOnlyList<string> newOrder) : EventArgs
{
    public IReadOnlyList<string> PreviousOrder { get; } = previousOrder;
    public IReadOnlyList<string> NewOrder { get; } = newOrder;
}
