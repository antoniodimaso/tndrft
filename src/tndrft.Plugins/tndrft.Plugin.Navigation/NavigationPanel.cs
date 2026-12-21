using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.Plugin.Navigation;

internal sealed class NavigationPanel :
    UserControl,
    IDisposable
{
    private const string ExpandedNodesSettingPrefix = "ui.expanded-nodes.v1.";
    private const string DragDataPrefix = "tndrft.navigation.node:";
    // The two-pixel edge is intrinsic hit feedback, not theme appearance.
    private const double DropEdgeThickness = 2;
    private readonly PluginContext _context;
    private readonly TreeView _tree = new();
    private readonly ObservableCollection<NavigationItem> _roots = [];
    private readonly Dictionary<Guid, NavigationItem> _itemsById = [];
    private Bitmap? _folderIcon;
    private Bitmap? _pageIcon;
    private NavigationItem? _selected;
    private readonly HashSet<Guid> _expandedNodeIds = [];
    private readonly SemaphoreSlim _settingsWriteGate = new(1, 1);
    private readonly object _refreshRequestGate = new();
    private Task? _refreshLoop;
    private Guid? _pendingSelectedId;
    private long _refreshRequestVersion;
    private bool _refreshRequested;
    private NavigationItem? _draggedItem;
    private Guid? _expandedDocumentId;
    private long _selectionGeneration;
    private Border? _dropTarget;
    private bool _suppressSelection;
    private bool _disposed;

    public NavigationPanel(PluginContext context)
    {
        _context = context;
        _tree.ItemsSource = _roots;
        _tree.ItemTemplate = CreateItemTemplate();
        _tree.Styles.Add(new Style(selector => selector.OfType<TreeViewItem>())
        {
            Setters =
            {
                new Setter(
                    TreeViewItem.IsExpandedProperty,
                    new Binding(nameof(NavigationItem.IsExpanded)) { Mode = BindingMode.TwoWay })
            }
        });
        _tree.ContextMenu = CreateContextMenu(rootContext: true);
        DragDrop.SetAllowDrop(_tree, true);
        DragDrop.AddDragOverHandler(_tree, OnRootDragOver);
        DragDrop.AddDropHandler(_tree, OnRootDrop);
        _tree.SelectionChanged += OnSelectionChanged;
        _tree.PointerPressed += OnTreePointerPressed;
        Content = BuildView();
        _context.Documents.Changed += OnChanged;
        _ = RefreshAsync();
        _ = LoadIconsAsync();
    }

    private FuncTreeDataTemplate<NavigationItem> CreateItemTemplate()
        => new(
            (item, _) =>
            {
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal
                };
                SemanticTheme.BindRequired(
                    row, StackPanel.SpacingProperty, PluginSemanticResources.StandardSpacing);
                SemanticTheme.BindRequired(
                    row, StackPanel.MarginProperty, PluginSemanticResources.TreeRowMargin);
                var iconSize = SemanticTheme.Require(this, PluginSemanticResources.CompactIconSize);
                if (item is not null)
                {
                    if (item.Depth > 0)
                    {
                        row.Children.Add(new Border { Width = item.Depth * iconSize });
                    }
                }
                Bitmap? icon = item is null
                    ? null
                    : item.Kind == PluginDocumentNodeKind.Section ? _folderIcon : _pageIcon;
                if (icon is not null)
                {
                    row.Children.Add(new Image
                    {
                        Source = icon,
                        Width = iconSize,
                        Height = iconSize,
                        Stretch = Avalonia.Media.Stretch.Uniform
                    });
                }
                else
                {
                    row.Children.Add(new TextBlock
                    {
                        Text = item?.Kind == PluginDocumentNodeKind.Section ? "📁" : "📄",
                        Width = iconSize
                    });
                }
                row.Children.Add(new TextBlock
                {
                    Text = item?.Title ?? string.Empty,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var container = new Border
                {
                    Child = row,
                    Tag = item
                };
                SemanticTheme.BindBrush(container, Border.BorderBrushProperty, "SelectionBrush");
                if (item is not null)
                {
                    container.ContextMenu = CreateContextMenu(item);
                    container.PointerPressed += OnItemPointerPressed;
                    DragDrop.SetAllowDrop(container, true);
                    DragDrop.AddDragOverHandler(container, OnItemDragOver);
                    DragDrop.AddDropHandler(container, OnItemDrop);
                }

                return container;
            },
            item => item?.Children ?? []);

    private async Task LoadIconsAsync()
    {
        var assets = _context.PackageAssets;
        if (assets is null || !assets.Exists("Assets/folder.png") || !assets.Exists("Assets/page.png")) return;
        try
        {
            using var folder = await assets.OpenReadAsync("Assets/folder.png", _context.ShutdownToken);
            using var page = await assets.OpenReadAsync("Assets/page.png", _context.ShutdownToken);
            if (folder is null || page is null || _disposed) return;
            _folderIcon = new Bitmap(folder);
            _pageIcon = new Bitmap(page);
            Dispatcher.UIThread.Post(() => _tree.ItemTemplate = CreateItemTemplate());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "load navigation icons");
        }
    }

    private TreeView BuildView()
        => _tree;

    private void OnChanged(object? sender, PluginDocumentChangedEventArgs e)
    {
        if (e.Changes.AffectsEntireDocument || e.Changes.StructureChanged)
        {
            if (Dispatcher.UIThread.CheckAccess())
                _ = RefreshAsync(_selected?.NodeId);
            else
                Dispatcher.UIThread.Post(() => _ = RefreshAsync(_selected?.NodeId));
        }
    }

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(_tree);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed) return;
        if (!IsNavigationItemSource(e.Source)) ClearSelection();
    }

    private static bool IsNavigationItemSource(object? source)
        => source is Control { DataContext: NavigationItem }
            or Border { Tag: NavigationItem };

    private async void OnItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: NavigationItem item }
            || !e.GetCurrentPoint((Control)sender).Properties.IsLeftButtonPressed)
        {
            return;
        }

        SelectContextItem(item);
        _draggedItem = item;
        try
        {
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(DragDataPrefix + item.NodeId.ToString("D")));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        }
        catch (OperationCanceledException)
        {
            // Drag cancellation is a normal UI outcome, including when the
            // pointer leaves the window or the panel is being disposed.
        }
        catch (Exception exception)
        {
            _context.Logger.LogError(exception, "drag navigation node");
        }
        finally
        {
            if (ReferenceEquals(_draggedItem, item)) _draggedItem = null;
            ClearDropVisual();
        }
    }

    private void OnItemDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Border { Tag: NavigationItem target } container
            || !TryGetDraggedNode(e, out var source)
            || !TryGetDropPlacement(source, target, e.GetPosition(container).Y, container.Bounds.Height, out var placement))
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            ClearDropVisual();
            return;
        }

        ShowDropVisual(container, placement);
        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    private async void OnItemDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Border { Tag: NavigationItem target } container
            || !TryGetDraggedNode(e, out var source)
            || !TryGetDropPlacement(source, target, e.GetPosition(container).Y, container.Bounds.Height, out var placement))
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            ClearDropVisual();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
        ClearDropVisual();
        await ObserveUiOperationAsync(
            "drop navigation node",
            () => MoveAsync(source.NodeId, target.NodeId, placement));
    }

    private void OnRootDragOver(object? sender, DragEventArgs e)
    {
        if (IsNavigationItemSource(e.Source)) return;
        if (!TryGetDraggedNode(e, out _))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        ClearDropVisual();
        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    private async void OnRootDrop(object? sender, DragEventArgs e)
    {
        if (IsNavigationItemSource(e.Source)) return;
        if (!TryGetDraggedNode(e, out var source))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
        ClearDropVisual();
        await ObserveUiOperationAsync(
            "move navigation node to root",
            () => MoveAsync(source.NodeId, targetNodeId: null, PluginDocumentNodeMovePlacement.Root));
    }

    private bool TryGetDraggedNode(DragEventArgs e, out NavigationItem source)
    {
        source = null!;
        var text = e.DataTransfer.TryGetText();
        if (text is null
            || !text.StartsWith(DragDataPrefix, StringComparison.Ordinal)
            || !Guid.TryParse(text[DragDataPrefix.Length..], out var sourceId))
        {
            return false;
        }

        if (_draggedItem is { } draggedItem && draggedItem.NodeId == sourceId)
        {
            source = draggedItem;
            return true;
        }

        return _itemsById.TryGetValue(sourceId, out source!);
    }

    private static bool TryGetDropPlacement(
        NavigationItem source,
        NavigationItem target,
        double pointerY,
        double targetHeight,
        out PluginDocumentNodeMovePlacement placement)
    {
        placement = PluginDocumentNodeMovePlacement.After;
        if (source.NodeId == target.NodeId || IsDescendant(source, target))
        {
            return false;
        }

        var ratio = targetHeight <= 0 ? 0.5 : pointerY / targetHeight;
        if (target.Kind == PluginDocumentNodeKind.Section && ratio is >= 0.25 and <= 0.75)
        {
            placement = PluginDocumentNodeMovePlacement.Inside;
        }
        else
        {
            placement = ratio < 0.5
                ? PluginDocumentNodeMovePlacement.Before
                : PluginDocumentNodeMovePlacement.After;
        }

        return true;
    }

    private static bool IsDescendant(NavigationItem ancestor, NavigationItem item)
    {
        for (var parent = item.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, ancestor)) return true;
        }

        return false;
    }

    private void ShowDropVisual(Border target, PluginDocumentNodeMovePlacement placement)
    {
        ClearDropVisual();
        _dropTarget = target;
        target.Background = placement == PluginDocumentNodeMovePlacement.Inside
            ? SemanticTheme.RequireBrush(this, "DropTargetHighlightBrush")
            : SemanticTheme.RequireBrush(this, "TransparentBrush");
        target.BorderThickness = placement switch
        {
            PluginDocumentNodeMovePlacement.Before => new Thickness(0, DropEdgeThickness, 0, 0),
            PluginDocumentNodeMovePlacement.After => new Thickness(0, 0, 0, DropEdgeThickness),
            _ => new Thickness(0)
        };
    }

    private void ClearDropVisual()
    {
        if (_dropTarget is null) return;
        _dropTarget.Background = SemanticTheme.RequireBrush(this, "TransparentBrush");
        _dropTarget.BorderThickness = new Thickness(0);
        _dropTarget = null;
    }

    private async Task MoveAsync(
        Guid sourceNodeId,
        Guid? targetNodeId,
        PluginDocumentNodeMovePlacement placement)
    {
        var result = await ExecuteAsync(new MovePluginNodeRequest(sourceNodeId, targetNodeId, placement));
        if (!result.Succeeded) return;

        if (targetNodeId is { } parentId && placement == PluginDocumentNodeMovePlacement.Inside)
        {
            _expandedNodeIds.Add(parentId);
        }

        await RefreshAsync(sourceNodeId);
    }

    private void ClearSelection()
    {
        if (_selected is null && _tree.SelectedItem is null) return;
        _selected = null;
        _suppressSelection = true;
        try
        {
            _tree.SelectedItem = null;
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private async void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            _selected = _tree.SelectedItem as NavigationItem;
            if (_suppressSelection || _selected?.Kind != PluginDocumentNodeKind.Page) return;

            var generation = Interlocked.Increment(ref _selectionGeneration);
            var result = await ExecuteAsync(
                new SelectPluginPageRequest(_selected.NodeId),
                showError: false);
            if (generation != Volatile.Read(ref _selectionGeneration)) return;
            if (!result.Succeeded && result.Error is { } error)
                await _context.Interactions.ShowInfoAsync(error, cancellationToken: _context.ShutdownToken);
        }
        catch (OperationCanceledException)
        {
            // Selection changes can race with panel disposal during shutdown.
        }
        catch (Exception exception)
        {
            _context.Logger.LogError(exception, "select navigation page");
        }
    }

    private async Task CreateAsync(bool chapter, bool createAtRoot = false)
    {
        var title = await _context.Interactions.PromptAsync(new PluginPromptRequest(
            chapter ? "Chapter name" : "Page name",
            chapter ? "New chapter" : "New page"));
        if (title is null) return;
        var request = chapter
            ? (PluginDocumentRequest)new CreatePluginChapterRequest(_selected?.NodeId, title)
            : new CreatePluginPageRequest(_selected?.NodeId, title);
        var result = await ExecuteAsync(request);
        if (result.NodeId is not { } nodeId) return;

        if (!chapter && createAtRoot)
        {
            var moveResult = await ExecuteAsync(new MovePluginNodeRequest(
                nodeId,
                TargetNodeId: null,
                PluginDocumentNodeMovePlacement.Root));
            if (!moveResult.Succeeded) return;
        }

        await RefreshAsync(nodeId);
    }

    private async Task RenameAsync()
    {
        if (_selected is null) return;
        var title = await _context.Interactions.PromptAsync(new PluginPromptRequest("Name", _selected.Title));
        if (title is null) return;
        await ExecuteAsync(new RenamePluginNodeRequest(_selected.NodeId, title));
    }

    private async Task DeleteAsync()
    {
        if (_selected is null) return;
        if (!await _context.Interactions.ConfirmAsync($"Delete '{_selected.Title}' and its contents?")) return;
        var result = await ExecuteAsync(new DeletePluginNodeRequest(_selected.NodeId));
        if (result.NodeId is { } nodeId) await RefreshAsync(nodeId);
    }

    private async Task<PluginOperationResult> ExecuteAsync(
        PluginDocumentRequest request,
        bool showError = true)
    {
        try
        {
            var result = await _context.Documents.ExecuteAsync(request, _context.ShutdownToken);
            if (showError && !result.Succeeded && result.Error is { } error)
                await _context.Interactions.ShowInfoAsync(error, cancellationToken: _context.ShutdownToken);
            return result;
        }
        catch (OperationCanceledException)
        {
            return PluginOperationResult.Failure("The navigation operation was cancelled.");
        }
        catch (Exception exception)
        {
            _context.Logger.LogError(exception, "execute navigation operation");
            return PluginOperationResult.Failure("The navigation operation could not be completed.");
        }
    }

    private async Task ObserveUiOperationAsync(string operation, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            // UI operations may be cancelled by drag cancellation or shutdown.
        }
        catch (Exception exception)
        {
            _context.Logger.LogError(exception, operation);
        }
    }

    private Task RefreshAsync() => RefreshAsync(null);

    private Task RefreshAsync(Guid? selectedId)
    {
        lock (_refreshRequestGate)
        {
            if (_disposed) return Task.CompletedTask;
            _pendingSelectedId = selectedId;
            _refreshRequested = true;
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
                Guid? selectedId;
                long requestVersion;
                lock (_refreshRequestGate)
                {
                    if (!_refreshRequested) return;
                    _refreshRequested = false;
                    selectedId = _pendingSelectedId;
                    _pendingSelectedId = null;
                    requestVersion = _refreshRequestVersion;
                }

                try
                {
                    await RefreshCoreAsync(selectedId, requestVersion);
                }
                catch (OperationCanceledException) when (_context.ShutdownToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    _context.Logger.LogError(exception, "refresh navigation panel");
                }
            }
        }
        finally
        {
            lock (_refreshRequestGate)
            {
                _refreshLoop = null;
                if (_refreshRequested && !_disposed)
                {
                    _refreshLoop = ProcessRefreshQueueAsync();
                }
            }
        }
    }

    private async Task RefreshCoreAsync(Guid? selectedId, long requestVersion)
    {
        var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
        await RestoreExpandedNodesAsync(snapshot.DocumentId);

        var nextItemsById = new Dictionary<Guid, NavigationItem>();
        var nextRoots = snapshot.Nodes
            .Select(node => CreateItem(node, depth: 0, nextItemsById))
            .ToArray();

        await Dispatcher.UIThread.InvokeAsync(
            () =>
            {
                lock (_refreshRequestGate)
                {
                    if (_disposed || _refreshRequested || requestVersion != _refreshRequestVersion) return;

                    _roots.Clear();
                    _itemsById.Clear();
                    foreach (var root in nextRoots) _roots.Add(root);
                    foreach (var pair in nextItemsById) _itemsById.Add(pair.Key, pair.Value);

                    var target = selectedId ?? snapshot.CurrentPageNodeId;
                    _suppressSelection = true;
                    try
                    {
                        _selected = Find(target) ?? Find(snapshot.CurrentPageNodeId);
                        _tree.SelectedItem = _selected;
                    }
                    finally
                    {
                        _suppressSelection = false;
                    }
                }
            },
            DispatcherPriority.Normal,
            _context.ShutdownToken);
    }

    private NavigationItem CreateItem(
        PluginDocumentNodeSnapshot node,
        int depth,
        Dictionary<Guid, NavigationItem> itemsById)
    {
        var item = new NavigationItem(
            node.NodeId,
            node.Title,
            node.Kind,
            depth,
            _expandedNodeIds,
            OnExpansionChanged);
        itemsById[item.NodeId] = item;
        item.SetChildren(node.Children
            .Select(child => CreateItem(child, depth + 1, itemsById))
            .ToArray());
        return item;
    }

    private async Task RestoreExpandedNodesAsync(Guid documentId)
    {
        if (_expandedDocumentId == documentId) return;
        _expandedDocumentId = documentId;
        _expandedNodeIds.Clear();
        try
        {
            var value = await _context.Settings.GetAsync(
                ExpandedNodesSettingPrefix + documentId.ToString("N"),
                _context.ShutdownToken);
            if (string.IsNullOrWhiteSpace(value)) return;
            foreach (var nodeId in JsonSerializer.Deserialize<Guid[]>(value) ?? [])
            {
                if (nodeId != Guid.Empty) _expandedNodeIds.Add(nodeId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "restore navigation expansion state");
        }
    }

    private void OnExpansionChanged()
    {
        if (_expandedDocumentId is not { } documentId || _disposed) return;
        var expandedNodeIds = _expandedNodeIds.Order().ToArray();
        _ = PersistExpandedNodesAsync(documentId, expandedNodeIds);
    }

    private async Task PersistExpandedNodesAsync(Guid documentId, Guid[] expandedNodeIds)
    {
        var entered = false;
        try
        {
            await _settingsWriteGate.WaitAsync(_context.ShutdownToken);
            entered = true;
            await _context.Settings.SetAsync(
                ExpandedNodesSettingPrefix + documentId.ToString("N"),
                JsonSerializer.Serialize(expandedNodeIds),
                _context.ShutdownToken);
        }
        catch (OperationCanceledException)
        {
            // A queued preference write is disposable work during shutdown.
        }
        catch (Exception exception)
        {
            _context.Logger.LogError(exception, "persist navigation expansion state");
        }
        finally
        {
            if (entered) _settingsWriteGate.Release();
        }
    }

    internal Task CreateChapterAtRootAsync()
        => ObserveUiOperationAsync("create navigation chapter", () => CreateAsync(chapter: true, createAtRoot: true));

    internal Task CreatePageAtRootAsync()
        => ObserveUiOperationAsync("create navigation page", () => CreateAsync(chapter: false, createAtRoot: true));

    internal Task RenameSelectedAsync()
        => ObserveUiOperationAsync("rename navigation node", RenameAsync);

    internal Task DeleteSelectedAsync()
        => ObserveUiOperationAsync("delete navigation node", DeleteAsync);

    private ContextMenu CreateContextMenu(NavigationItem? contextItem = null, bool rootContext = false)
    {
        var menu = new ContextMenu();
        AddActionItems(menu.Items, contextItem, rootContext);
        return menu;
    }

    private void AddActionItems(IList items, NavigationItem? contextItem = null, bool rootContext = false)
    {
        items.Add(CreateActionItem("New chapter", async () =>
        {
            SelectContextItem(contextItem, rootContext);
            await CreateAsync(chapter: true, createAtRoot: rootContext);
        }));
        items.Add(CreateActionItem("New page", async () =>
        {
            SelectContextItem(contextItem, rootContext);
            await CreateAsync(chapter: false, createAtRoot: rootContext);
        }));
        items.Add(new Separator());
        items.Add(CreateActionItem("Rename selected", async () =>
        {
            SelectContextItem(contextItem, rootContext);
            await RenameAsync();
        }));
        items.Add(CreateActionItem("Delete selected", async () =>
        {
            SelectContextItem(contextItem, rootContext);
            await DeleteAsync();
        }));
    }

    private MenuItem CreateActionItem(string header, Func<Task> action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => _ = ObserveUiOperationAsync($"navigation action '{header}'", action);
        return item;
    }

    private void SelectContextItem(NavigationItem? item, bool rootContext = false)
    {
        if (item is null)
        {
            if (rootContext) ClearSelection();
            return;
        }
        _selected = item;
        _suppressSelection = true;
        try
        {
            _tree.SelectedItem = item;
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private NavigationItem? Find(Guid? nodeId)
        => nodeId is { } id && _itemsById.TryGetValue(id, out var item) ? item : null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _context.Documents.Changed -= OnChanged;
        _tree.SelectionChanged -= OnSelectionChanged;
        _tree.PointerPressed -= OnTreePointerPressed;
        _folderIcon?.Dispose();
        _pageIcon?.Dispose();
    }

    private sealed class NavigationItem(
        Guid nodeId,
        string title,
        PluginDocumentNodeKind kind,
        int depth,
        HashSet<Guid> expandedNodeIds,
        Action expansionChanged) : INotifyPropertyChanged
    {
        public Guid NodeId { get; } = nodeId;
        public string Title { get; } = title;
        public PluginDocumentNodeKind Kind { get; } = kind;
        public int Depth { get; } = depth;
        public NavigationItem? Parent { get; private set; }
        public IReadOnlyList<NavigationItem> Children { get; private set; } = [];
        public bool IsExpanded
        {
            get => expandedNodeIds.Contains(NodeId);
            set
            {
                if (value == expandedNodeIds.Contains(NodeId)) return;
                if (value) expandedNodeIds.Add(NodeId);
                else expandedNodeIds.Remove(NodeId);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
                expansionChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetChildren(IReadOnlyList<NavigationItem> children)
        {
            Children = children;
            foreach (var child in children) child.Parent = this;
        }

        public IEnumerable<NavigationItem> Traverse()
        {
            yield return this;
            foreach (var child in Children.SelectMany(item => item.Traverse())) yield return child;
        }
    }
}
