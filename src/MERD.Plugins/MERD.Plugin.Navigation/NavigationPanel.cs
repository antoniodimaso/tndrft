using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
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
using Avalonia.VisualTree;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Navigation;

internal sealed class NavigationPanel : UserControl, IDisposable
{
    private readonly PluginContext _context;
    private readonly TreeView _tree = new();
    private readonly ObservableCollection<NavigationItem> _roots = [];
    private Bitmap? _folderIcon;
    private Bitmap? _pageIcon;
    private NavigationItem? _selected;
    private readonly HashSet<Guid> _expandedNodeIds = [];
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private long _selectionGeneration;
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
        _tree.ContextMenu = CreateContextMenu();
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
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Margin = new Thickness(3, 3)
                };
                if (item is not null)
                {
                    for (var index = 0; index < item.AncestorHasNextSibling.Count; index++)
                    {
                        row.Children.Add(CreateGuide(
                            through: item.AncestorHasNextSibling[index],
                            current: false,
                            hasNextSibling: false));
                    }
                    if (item.Depth > 0)
                    {
                        row.Children.Add(CreateGuide(
                            through: true,
                            current: true,
                            hasNextSibling: item.HasNextSibling));
                    }
                    row.ContextMenu = CreateContextMenu(item);
                }
                Bitmap? icon = item is null
                    ? null
                    : item.Kind == PluginDocumentNodeKind.Section ? _folderIcon : _pageIcon;
                if (icon is not null)
                {
                    row.Children.Add(new Image
                    {
                        Source = icon,
                        Width = 18,
                        Height = 18,
                        Stretch = Avalonia.Media.Stretch.Uniform
                    });
                }
                else
                {
                    row.Children.Add(new TextBlock
                    {
                        Text = item?.Kind == PluginDocumentNodeKind.Section ? "📁" : "📄",
                        Width = 18
                    });
                }
                row.Children.Add(new TextBlock
                {
                    Text = item?.Title ?? string.Empty,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });
                return row;
            },
            item => item?.Children ?? []);

    private static Grid CreateGuide(bool through, bool current, bool hasNextSibling)
    {
        var grid = new Grid
        {
            Width = 18,
            Height = 24,
            RowDefinitions = new RowDefinitions("*,*")
        };
        var lineBrush = Brushes.Gray;
        AddVertical(grid, lineBrush, row: 0, visible: current || through);
        AddVertical(grid, lineBrush, row: 1, visible: current ? hasNextSibling : through);
        if (current)
        {
            grid.Children.Add(new Border
            {
                Width = 9,
                Height = 1,
                Background = lineBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9, 0, 0, 0)
            });
        }
        return grid;
    }

    private static void AddVertical(Grid grid, IBrush brush, int row, bool visible)
    {
        var line = new Border
        {
            Width = 1,
            Background = brush,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsVisible = visible
        };
        Grid.SetRow(line, row);
        grid.Children.Add(line);
    }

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

    private Grid BuildView()
    {
        var actions = new Button
        {
            Content = "+",
            Padding = new Thickness(7, 2),
            MinWidth = 28,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Flyout = CreateActionFlyout()
        };
        ToolTip.SetTip(actions, "Navigation actions");

        var header = new Border
        {
            Padding = new Thickness(8, 6),
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new DockPanel
            {
                LastChildFill = true,
                Children =
                {
                    actions,
                    new TextBlock
                    {
                        Text = "Navigation",
                        FontSize = 18,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            }
        };
        DockPanel.SetDock(actions, Dock.Right);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        grid.Children.Add(header);
        Grid.SetRow(_tree, 1);
        grid.Children.Add(_tree);
        return grid;
    }

    private void OnChanged(object? sender, PluginDocumentChangedEventArgs e)
        => _ = RefreshAsync(_selected?.NodeId);

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(_tree);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed) return;
        if (FindTreeViewItem(e.Source as Visual) is null) ClearSelection();
    }

    private static TreeViewItem? FindTreeViewItem(Visual? visual)
    {
        while (visual is not null)
        {
            if (visual is TreeViewItem item) return item;
            visual = visual.GetVisualParent();
        }

        return null;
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

    private async Task CreateAsync(bool chapter)
    {
        var title = await _context.Interactions.PromptAsync(new PluginPromptRequest(
            chapter ? "Chapter name" : "Page name",
            chapter ? "New chapter" : "New page"));
        if (title is null) return;
        var request = chapter
            ? (PluginDocumentRequest)new CreatePluginChapterRequest(_selected?.NodeId, title)
            : new CreatePluginPageRequest(_selected?.NodeId, title);
        var result = await ExecuteAsync(request);
        if (result.NodeId is { } nodeId) await RefreshAsync(nodeId);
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
        var result = await _context.Documents.ExecuteAsync(request, _context.ShutdownToken);
        if (showError && !result.Succeeded && result.Error is { } error)
            await _context.Interactions.ShowInfoAsync(error, cancellationToken: _context.ShutdownToken);
        return result;
    }

    private Task RefreshAsync() => RefreshAsync(null);

    private async Task RefreshAsync(Guid? selectedId)
    {
        await _refreshGate.WaitAsync(_context.ShutdownToken);
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            _roots.Clear();
            foreach (var (node, index) in snapshot.Nodes.Select((node, index) => (node, index)))
            {
                _roots.Add(CreateItem(node, depth: 0, [], index < snapshot.Nodes.Length - 1));
            }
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
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh navigation panel");
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private NavigationItem CreateItem(
        PluginDocumentNodeSnapshot node,
        int depth,
        IReadOnlyList<bool> ancestorHasNextSibling,
        bool hasNextSibling)
    {
        var item = new NavigationItem(
            node.NodeId,
            node.Title,
            node.Kind,
            depth,
            ancestorHasNextSibling,
            hasNextSibling,
            _expandedNodeIds);
        var childAncestors = ancestorHasNextSibling
            .Append(hasNextSibling)
            .ToArray();
        item.SetChildren(node.Children
            .Select((child, index) => CreateItem(
                child,
                depth + 1,
                childAncestors,
                index < node.Children.Length - 1))
            .ToArray());
        return item;
    }

    private MenuFlyout CreateActionFlyout()
    {
        var menu = new MenuFlyout();
        AddActionItems(menu.Items);
        return menu;
    }

    private ContextMenu CreateContextMenu(NavigationItem? contextItem = null)
    {
        var menu = new ContextMenu();
        AddActionItems(menu.Items, contextItem);
        return menu;
    }

    private void AddActionItems(IList items, NavigationItem? contextItem = null)
    {
        items.Add(CreateActionItem("New chapter", async () =>
        {
            SelectContextItem(contextItem);
            await CreateAsync(chapter: true);
        }));
        items.Add(CreateActionItem("New page", async () =>
        {
            SelectContextItem(contextItem);
            await CreateAsync(chapter: false);
        }));
        items.Add(new Separator());
        items.Add(CreateActionItem("Rename selected", async () =>
        {
            SelectContextItem(contextItem);
            await RenameAsync();
        }));
        items.Add(CreateActionItem("Delete selected", async () =>
        {
            SelectContextItem(contextItem);
            await DeleteAsync();
        }));
    }

    private static MenuItem CreateActionItem(string header, Func<Task> action)
    {
        var item = new MenuItem { Header = header };
        item.Click += async (_, _) => await action();
        return item;
    }

    private void SelectContextItem(NavigationItem? item)
    {
        if (item is null) return;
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
        => nodeId is null ? null : _roots.SelectMany(item => item.Traverse()).FirstOrDefault(item => item.NodeId == nodeId.Value);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _context.Documents.Changed -= OnChanged;
        _tree.SelectionChanged -= OnSelectionChanged;
        _tree.PointerPressed -= OnTreePointerPressed;
        _refreshGate.Dispose();
        _folderIcon?.Dispose();
        _pageIcon?.Dispose();
    }

    private sealed class NavigationItem(
        Guid nodeId,
        string title,
        PluginDocumentNodeKind kind,
        int depth,
        IReadOnlyList<bool> ancestorHasNextSibling,
        bool hasNextSibling,
        HashSet<Guid> expandedNodeIds) : INotifyPropertyChanged
    {
        public Guid NodeId { get; } = nodeId;
        public string Title { get; } = title;
        public PluginDocumentNodeKind Kind { get; } = kind;
        public int Depth { get; } = depth;
        public IReadOnlyList<bool> AncestorHasNextSibling { get; } = ancestorHasNextSibling;
        public bool HasNextSibling { get; } = hasNextSibling;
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
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetChildren(IReadOnlyList<NavigationItem> children) => Children = children;

        public IEnumerable<NavigationItem> Traverse()
        {
            yield return this;
            foreach (var child in Children.SelectMany(item => item.Traverse())) yield return child;
        }
    }
}
