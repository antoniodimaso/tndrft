using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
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
    private bool _disposed;

    public NavigationPanel(PluginContext context)
    {
        _context = context;
        _tree.ItemsSource = _roots;
        _tree.ItemTemplate = CreateItemTemplate();
        _tree.SelectionChanged += OnSelectionChanged;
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
        var addChapter = new Button { Content = "+ Chapter", Padding = new Thickness(7, 3) };
        var addPage = new Button { Content = "+ Page", Padding = new Thickness(7, 3) };
        var rename = new Button { Content = "Rename", Padding = new Thickness(7, 3) };
        var delete = new Button { Content = "Delete", Padding = new Thickness(7, 3) };
        addChapter.Click += async (_, _) => await CreateAsync(chapter: true);
        addPage.Click += async (_, _) => await CreateAsync(chapter: false);
        rename.Click += async (_, _) => await RenameAsync();
        delete.Click += async (_, _) => await DeleteAsync();

        var header = new Border
        {
            Padding = new Thickness(8),
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Navigation", FontSize = 18 },
                    new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 4, LineSpacing = 4, Children = { addChapter, addPage, rename, delete } }
                }
            }
        };
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        grid.Children.Add(header);
        Grid.SetRow(_tree, 1);
        grid.Children.Add(_tree);
        return grid;
    }

    private void OnChanged(object? sender, PluginDocumentChangedEventArgs e) => _ = RefreshAsync();

    private async void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _selected = _tree.SelectedItem as NavigationItem;
        if (_selected?.Kind == PluginDocumentNodeKind.Page)
            await ExecuteAsync(new SelectPluginPageRequest(_selected.NodeId));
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

    private async Task<PluginOperationResult> ExecuteAsync(PluginDocumentRequest request)
    {
        var result = await _context.Documents.ExecuteAsync(request, _context.ShutdownToken);
        if (!result.Succeeded && result.Error is { } error)
            await _context.Interactions.ShowInfoAsync(error, cancellationToken: _context.ShutdownToken);
        return result;
    }

    private Task RefreshAsync() => RefreshAsync(null);

    private async Task RefreshAsync(Guid? selectedId)
    {
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            _roots.Clear();
            foreach (var node in snapshot.Nodes) _roots.Add(CreateItem(node));
            var target = selectedId ?? snapshot.CurrentPageNodeId;
            _selected = Find(target);
            _tree.SelectedItem = _selected;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh navigation panel");
        }
    }

    private static NavigationItem CreateItem(PluginDocumentNodeSnapshot node)
        => new(node.NodeId, node.Title, node.Kind,
            node.Children.Select(CreateItem).ToArray());

    private NavigationItem? Find(Guid? nodeId)
        => nodeId is null ? null : _roots.SelectMany(item => item.Traverse()).FirstOrDefault(item => item.NodeId == nodeId.Value);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _context.Documents.Changed -= OnChanged;
        _tree.SelectionChanged -= OnSelectionChanged;
        _folderIcon?.Dispose();
        _pageIcon?.Dispose();
    }

    private sealed class NavigationItem(
        Guid nodeId,
        string title,
        PluginDocumentNodeKind kind,
        IReadOnlyList<NavigationItem> children)
    {
        public Guid NodeId { get; } = nodeId;
        public string Title { get; } = title;
        public PluginDocumentNodeKind Kind { get; } = kind;
        public IReadOnlyList<NavigationItem> Children { get; } = children;
        public string DisplayLabel => (Kind == PluginDocumentNodeKind.Section ? "📁 " : "📄 ") + Title;
        public IEnumerable<NavigationItem> Traverse()
        {
            yield return this;
            foreach (var child in Children.SelectMany(item => item.Traverse())) yield return child;
        }
    }
}
