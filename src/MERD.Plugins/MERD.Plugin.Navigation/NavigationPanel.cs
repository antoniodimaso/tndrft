using System.Collections.ObjectModel;
using Avalonia.Controls;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Navigation;

internal sealed class NavigationPanel : UserControl, IDisposable
{
    private readonly PluginContext _context;
    private readonly ListBox _pages = new();
    private readonly ObservableCollection<PageItem> _items = [];

    public NavigationPanel(PluginContext context)
    {
        _context = context;
        _pages.ItemsSource = _items;
        _pages.SelectionChanged += OnSelectionChanged;
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(8), Spacing = 8,
            Children = { new TextBlock { Text = "Navigation", FontSize = 18 }, _pages }
        };
        _context.Documents.Changed += OnChanged;
        _ = RefreshAsync();
    }

    private void OnChanged(object? sender, PluginDocumentChangedEventArgs e) => _ = RefreshAsync();

    private async void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_pages.SelectedItem is PageItem page)
            await _context.Documents.ExecuteAsync(new SelectPluginPageRequest(page.Id), _context.ShutdownToken);
    }

    private async Task RefreshAsync()
    {
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            var items = Traverse(snapshot.Nodes).Where(node => node.Kind == PluginDocumentNodeKind.Page)
                .Select(node => new PageItem(node.NodeId, node.Title)).ToArray();
            _items.Clear();
            foreach (var item in items) _items.Add(item);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh navigation panel");
        }
    }

    private static IEnumerable<PluginDocumentNodeSnapshot> Traverse(IEnumerable<PluginDocumentNodeSnapshot> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Traverse(node.Children)) yield return child;
        }
    }

    public void Dispose()
    {
        _context.Documents.Changed -= OnChanged;
        _pages.SelectionChanged -= OnSelectionChanged;
    }

    private sealed record PageItem(Guid Id, string Title)
    {
        public override string ToString() => Title;
    }
}
