using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace tndrft.Avalonia.Docking;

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
    private List<ToolbarCommandGroup>? _previewOrder;
    private ToolbarCommandGroup? _dragSource;
    private TopLevel? _dragTopLevel;
    private IPointer? _dragPointer;
    private ToolbarDragGhost? _dragGhost;
    private RenderTargetBitmap? _dragBitmap;
    private int _dragStartPage;
    private bool _hasValidDrop;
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
        SizeChanged += (_, _) =>
        {
            CancelDrag();
            RebuildPages(preserveAnchor: true);
        };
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
            if (!value) CancelDrag();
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
        CancelDrag();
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
        CancelDrag();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(groupIds);
        if (groupIds.Count != groupIds.Distinct(StringComparer.Ordinal).Count())
            throw new InvalidDataException("Toolbar order contains duplicate group identifiers.");
        _preferredOrder = groupIds.ToArray();
        RecomposeGroups();
    }

    public void ApplyPlacement(WorkspaceDockPlacement placement)
    {
        CancelDrag();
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
        CancelDrag();
        var previousOrder = OrderedGroupIds;
        _preferredOrder = [];
        RecomposeGroups();
        OrderChanged?.Invoke(this, new ToolbarOrderChangedEventArgs(previousOrder, OrderedGroupIds));
    }

    private void RecomposeGroups()
    {
        if (_dragSource is not null) CancelDrag();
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
        var displayedOrder = _previewOrder ?? _orderedGroups;
        foreach (var group in displayedOrder)
        {
            group.ApplyOrientation(Orientation, availableCrossAxis);
            group.Measure(Orientation == Orientation.Horizontal
                ? new Size(double.PositiveInfinity, Math.Max(availableCrossAxis, 1))
                : new Size(Math.Max(availableCrossAxis, 1), double.PositiveInfinity));
        }

        var extents = displayedOrder
            .Select(group => Orientation == Orientation.Horizontal
                ? group.DesiredSize.Width
                : group.DesiredSize.Height)
            .ToArray();
        var ranges = ToolbarPagePartitioner.Partition(extents, availableMainAxis);
        _pages.Clear();
        _pages.AddRange(ranges.Select(range => (IReadOnlyList<ToolbarCommandGroup>)
            displayedOrder.GetRange(range.Start, range.Count)));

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
    }

    private void DetachGroup(ToolbarCommandGroup group)
    {
        group.DragRequested -= OnGroupDragRequested;
        group.MoveRequested -= OnGroupMoveRequested;
        _groupSurface.Children.Remove(group);
    }

    private void OnGroupDragRequested(object? sender, PointerEventArgs args)
    {
        if (!_isReorderingEnabled
            || sender is not ToolbarCommandGroup group
            || !args.GetCurrentPoint(group).Properties.IsLeftButtonPressed
            || _dragSource is not null)
            return;
        var topLevel = TopLevel.GetTopLevel(this)
            ?? throw new InvalidOperationException("Toolbar drag requires an attached top-level window.");
        if (AdornerLayer.GetAdornerLayer(this) is null)
            throw new InvalidOperationException("Toolbar drag requires a window adorner layer.");
        var scaling = topLevel.RenderScaling;
        if (!double.IsFinite(scaling) || scaling <= 0
            || !double.IsFinite(group.Bounds.Width) || group.Bounds.Width <= 0
            || !double.IsFinite(group.Bounds.Height) || group.Bounds.Height <= 0)
            throw new InvalidOperationException("Toolbar drag requires a measured group and valid display scaling.");
        var bitmap = new RenderTargetBitmap(
            new PixelSize(
                (int)Math.Ceiling(group.Bounds.Width * scaling),
                (int)Math.Ceiling(group.Bounds.Height * scaling)),
            new Vector(96 * scaling, 96 * scaling));
        ToolbarDragGhost ghost;
        try
        {
            bitmap.Render(group);
            ghost = new ToolbarDragGhost(bitmap, group.Bounds.Size);
            AdornerLayer.SetIsClipEnabled(ghost, false);
            AdornerLayer.SetAdorner(this, ghost);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        _dragSource = group;
        _dragTopLevel = topLevel;
        _dragPointer = args.Pointer;
        _dragBitmap = bitmap;
        _dragGhost = ghost;
        _dragStartPage = _currentPage;
        _previewOrder = _orderedGroups.ToList();
        group.BeginDragPreview();
        topLevel.PointerMoved += OnDragPointerMoved;
        topLevel.PointerReleased += OnDragPointerReleased;
        topLevel.PointerCaptureLost += OnDragPointerCaptureLost;
        topLevel.AddHandler(KeyDownEvent, OnDragKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        args.Pointer.Capture(topLevel);
        UpdateDrag(args);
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

    private void OnDragPointerMoved(object? sender, PointerEventArgs args)
    {
        if (ReferenceEquals(args.Pointer, _dragPointer)) UpdateDrag(args);
    }

    private void OnDragPointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (!ReferenceEquals(args.Pointer, _dragPointer)) return;
        UpdateDrag(args);
        CompleteDrag(_hasValidDrop);
        args.Handled = true;
    }

    private void OnDragPointerCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        if (_dragSource is not null) CancelDrag();
    }

    private void OnDragKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape || _dragSource is null) return;
        CancelDrag();
        args.Handled = true;
    }

    private void UpdateDrag(PointerEventArgs args)
    {
        var source = _dragSource ?? throw new InvalidOperationException("Toolbar drag source is unavailable.");
        var position = args.GetPosition(this);
        _dragGhost!.SetPosition(new Point(
            position.X - source.DragGrabOffset.X,
            position.Y - source.DragGrabOffset.Y));

        if (!new Rect(Bounds.Size).Contains(position))
        {
            _hasValidDrop = false;
            StopPageHover();
            ApplyPreviewOrder(_orderedGroups.ToList());
            return;
        }

        if (_pager.IsVisible && IsInside(_previousPage, args))
        {
            HoverPage(-1);
            _hasValidDrop = false;
            return;
        }
        if (_pager.IsVisible && IsInside(_nextPage, args))
        {
            HoverPage(1);
            _hasValidDrop = false;
            return;
        }
        StopPageHover();

        var onPage = _pages[_currentPage].Where(group => !ReferenceEquals(group, source))
            .Select(group => (Item: group, Center: Orientation == Orientation.Horizontal
                ? group.Bounds.Center.X : group.Bounds.Center.Y))
            .ToArray();
        var axis = args.GetPosition(_groupSurface);
        var coordinate = Orientation == Orientation.Horizontal ? axis.X : axis.Y;
        var previewOrder = _previewOrder ?? throw new InvalidOperationException("Toolbar preview order is unavailable.");
        ApplyPreviewOrder(ToolbarPreviewPlanner.Place(previewOrder, source, onPage, coordinate));
        _hasValidDrop = true;
    }

    private static bool IsInside(Control control, PointerEventArgs args)
        => new Rect(control.Bounds.Size).Contains(args.GetPosition(control));

    private void HoverPage(int offset)
    {
        if (_pendingPageOffset == offset && _pageHoverTimer.IsEnabled) return;
        _pendingPageOffset = offset;
        _pageHoverTimer.Stop();
        if (_currentPage + offset >= 0 && _currentPage + offset < _pages.Count)
            _pageHoverTimer.Start();
    }

    private void ApplyPreviewOrder(List<ToolbarCommandGroup> order)
    {
        if (_previewOrder is null || _previewOrder.SequenceEqual(order)) return;
        _previewOrder = order;
        for (var index = 0; index < order.Count; index++)
        {
            var current = _groupSurface.Children.IndexOf(order[index]);
            if (current != index) _groupSurface.Children.Move(current, index);
        }
        RebuildPages(preserveAnchor: false);
        var sourcePage = _pages.FindIndex(page => page.Contains(_dragSource));
        if (sourcePage >= 0 && sourcePage != _currentPage)
        {
            _currentPage = sourcePage;
            ShowCurrentPage();
        }
        _groupSurface.UpdateLayout();
    }

    private void CompleteDrag(bool commit)
    {
        var source = _dragSource ?? throw new InvalidOperationException("Toolbar drag source is unavailable.");
        var desiredIndex = _previewOrder!.IndexOf(source);
        var originalIndex = _orderedGroups.IndexOf(source);
        EndDrag();
        if (commit)
        {
            _previewOrder = null;
            var insertionIndex = desiredIndex + (desiredIndex >= originalIndex ? 1 : 0);
            Reorder(source.GroupId, insertionIndex);
        }
        else
        {
            RestoreOriginalOrder();
        }
    }

    private void CancelDrag()
    {
        if (_dragSource is null) return;
        EndDrag();
        RestoreOriginalOrder();
    }

    private void EndDrag()
    {
        var source = _dragSource ?? throw new InvalidOperationException("Toolbar drag source is unavailable.");
        var topLevel = _dragTopLevel!;
        var pointer = _dragPointer!;
        _dragSource = null;
        _dragTopLevel = null;
        _dragPointer = null;
        _hasValidDrop = false;
        topLevel.PointerMoved -= OnDragPointerMoved;
        topLevel.PointerReleased -= OnDragPointerReleased;
        topLevel.PointerCaptureLost -= OnDragPointerCaptureLost;
        topLevel.RemoveHandler(KeyDownEvent, OnDragKeyDown);
        pointer.Capture(null);
        AdornerLayer.SetAdorner(this, null);
        _dragGhost = null;
        _dragBitmap?.Dispose();
        _dragBitmap = null;
        source.CompleteDrag();
        StopPageHover();
    }

    private void RestoreOriginalOrder()
    {
        _previewOrder = null;
        for (var index = 0; index < _orderedGroups.Count; index++)
        {
            var current = _groupSurface.Children.IndexOf(_orderedGroups[index]);
            if (current != index) _groupSurface.Children.Move(current, index);
        }
        _currentPage = _dragStartPage;
        RebuildPages(preserveAnchor: false);
    }

    private void OnPageHoverTimerTick(object? sender, EventArgs args)
    {
        _pageHoverTimer.Stop();
        ChangePage(_pendingPageOffset);
        if (_dragSource is not null
            && _pendingPageOffset != 0
            && _currentPage + _pendingPageOffset >= 0
            && _currentPage + _pendingPageOffset < _pages.Count)
            _pageHoverTimer.Start();
    }

    private void StopPageHover()
    {
        _pageHoverTimer.Stop();
        _pendingPageOffset = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        CancelDrag();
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
