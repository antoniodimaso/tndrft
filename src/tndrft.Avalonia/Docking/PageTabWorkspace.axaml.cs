using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using tndrft.Avalonia.Services;

namespace tndrft.Avalonia.Docking;

public sealed partial class PageTabWorkspace : UserControl
{
    private readonly List<PageTabItem> _tabs = [];
    private Point? _dragStart;
    private int _dragIndex = -1;

    public PageTabWorkspace()
    {
        InitializeComponent();
    }

    public event EventHandler<PageTabActivatedEventArgs>? TabActivated;
    public event EventHandler<PageTabClosedEventArgs>? TabClosed;
    public event EventHandler<PageTabReorderedEventArgs>? TabReordered;

    public IReadOnlyList<PageTabItem> Tabs => _tabs;

    public void SetTabs(IEnumerable<PageTabItem> tabs)
    {
        _tabs.Clear();
        _tabs.AddRange(tabs);
        Rebuild();
    }

    private void Rebuild()
    {
        TabStrip.Children.Clear();
        for (var index = 0; index < _tabs.Count; index++)
        {
            var tab = _tabs[index];
            var title = new Button
            {
                Content = tab.IsEmpty ? "No page" : tab.Title,
                Tag = index,
                Padding = new global::Avalonia.Thickness(10, 4),
                MinHeight = 26,
                HorizontalContentAlignment = global::Avalonia.Layout.HorizontalAlignment.Left,
                Background = null,
                BorderThickness = new global::Avalonia.Thickness(0)
            };
            title.Classes.Add("page-tab");
            if (tab.IsActive) title.Classes.Add("active");
            if (tab.IsDirty) title.Classes.Add("dirty");
            title.PointerPressed += OnTabPointerPressed;
            title.PointerMoved += OnTabPointerMoved;
            title.PointerReleased += OnTabPointerReleased;
            title.Click += OnTabClick;

            var close = new Button
            {
                Content = "×",
                Tag = index,
                Padding = new global::Avalonia.Thickness(5, 1),
                MinWidth = 24,
                MinHeight = 24,
                Background = null,
                BorderThickness = new global::Avalonia.Thickness(0),
                IsVisible = !tab.IsEmpty
            };
            close.Classes.Add("page-tab-close");
            close.Click += OnCloseClick;

            var shell = new Border
            {
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    Children =
                    {
                        title,
                        close
                    }
                },
                Background = tab.IsActive
                    ? UiThemeService.GetBrush("PageTabActiveBrush")
                    : null,
                CornerRadius = UiThemeService.GetResource<global::Avalonia.CornerRadius>("PageTabCornerRadius")
            };
            Grid.SetColumn(close, 1);
            TabStrip.Children.Add(shell);
        }
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index } && index >= 0 && index < _tabs.Count)
        {
            var tab = _tabs[index];
            if (!tab.IsEmpty && tab.PageNodeId is { } pageNodeId)
            {
                TabActivated?.Invoke(this, new PageTabActivatedEventArgs(pageNodeId));
            }
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index } && index >= 0 && index < _tabs.Count)
        {
            var tab = _tabs[index];
            if (!tab.IsEmpty && tab.PageNodeId is { } pageNodeId)
            {
                TabClosed?.Invoke(this, new PageTabClosedEventArgs(pageNodeId));
            }
        }
    }

    private void OnTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Button { Tag: int index } || index < 0 || index >= _tabs.Count) return;
        _dragStart = e.GetPosition(this);
        _dragIndex = index;
        e.Pointer.Capture((Control)sender);
    }

    private void OnTabPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not { } start || _dragIndex < 0) return;
        var current = e.GetPosition(this);
        if (Math.Abs(current.X - start.X) < 8) return;
        var target = FindDropIndex(current.X);
        if (target == _dragIndex || target < 0 || target >= _tabs.Count) return;
        var item = _tabs[_dragIndex];
        _tabs.RemoveAt(_dragIndex);
        if (target > _dragIndex) target--;
        _tabs.Insert(target, item);
        _dragIndex = target;
        Rebuild();
        if (item.PageNodeId is { } pageNodeId)
        {
            TabReordered?.Invoke(this, new PageTabReorderedEventArgs(pageNodeId, target));
        }
    }

    private void OnTabPointerReleased(object? sender, PointerEventArgs e)
    {
        e.Pointer.Capture(null);
        _dragStart = null;
        _dragIndex = -1;
    }

    private int FindDropIndex(double x)
    {
        for (var index = 0; index < TabStrip.Children.Count; index++)
        {
            if (x < TabStrip.Children[index].Bounds.Center.X) return index;
        }
        return _tabs.Count - 1;
    }
}

public sealed record PageTabItem(
    Guid? DocumentId,
    Guid? PageNodeId,
    string Title,
    bool IsActive,
    bool IsDirty = false,
    bool IsEmpty = false);

public sealed class PageTabActivatedEventArgs(Guid pageNodeId) : EventArgs
{
    public Guid PageNodeId { get; } = pageNodeId;
}

public sealed class PageTabClosedEventArgs(Guid pageNodeId) : EventArgs
{
    public Guid PageNodeId { get; } = pageNodeId;
}

public sealed class PageTabReorderedEventArgs(Guid pageNodeId, int index) : EventArgs
{
    public Guid PageNodeId { get; } = pageNodeId;
    public int Index { get; } = index;
}
