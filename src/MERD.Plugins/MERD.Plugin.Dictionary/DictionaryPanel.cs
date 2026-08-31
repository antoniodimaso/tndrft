using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Dictionary;

internal sealed class DictionaryPanel : UserControl, IDisposable
{
    private const string CollapsedGroupsSettingKey = "ui.collapsed-groups.v1";
    private readonly PluginContext _context;
    private readonly DictionaryRuntime _runtime;
    private readonly TextBox _search = new() { PlaceholderText = "Search dictionary" };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _groups = new() { Margin = new Thickness(8, 6), Spacing = 1 };
    private readonly TextBlock _empty = new() { Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _term = new() { FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _source = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _definition = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _sourceButton = new();
    private readonly ObservableCollection<DictionaryEntryItem> _items = [];
    private readonly HashSet<string> _collapsedGroups = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly SemaphoreSlim _settingsWriteGate = new(1, 1);
    private CancellationTokenSource? _searchDebounceCancellation;
    private Task _initialization = Task.CompletedTask;
    private DictionaryEntryItem? _selected;
    private bool _disposed;

    public DictionaryPanel(PluginContext context, DictionaryRuntime runtime)
    {
        _context = context;
        _runtime = runtime;
        _search.TextChanged += OnSearchChanged;
        Content = BuildView();
        _runtime.EntriesChanged += OnEntriesChanged;
        _runtime.EntryActivated += OnEntryActivated;
        _initialization = InitializeAsync();
    }

    private Grid BuildView()
    {
        SemanticTheme.BindBrush(_source, TextBlock.ForegroundProperty, "SelectionBrush");
        var header = new Border
        {
            Padding = new Thickness(8),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                RowSpacing = 6,
                Children =
                {
                    new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                        Children =
                        {
                            new TextBlock { Text = "Dictionary", FontWeight = FontWeight.SemiBold },
                            _summary
                        }
                    },
                    _search
                }
            }
        };
        SemanticTheme.BindBrush(header, Border.BorderBrushProperty, "BorderBrush");
        Grid.SetColumn(_summary, 1);
        Grid.SetRow(_search, 1);

        var list = new Grid();
        list.Children.Add(new ScrollViewer { Content = _groups });
        list.Children.Add(_empty);

        var detail = new Border
        {
            Padding = new Thickness(12, 10),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new StackPanel
            {
                Spacing = 7,
                Children =
                {
                    _term,
                    _sourceButton,
                    _definition
                }
            }
        };
        SemanticTheme.BindBrush(detail, Border.BorderBrushProperty, "BorderBrush");
        _sourceButton.HorizontalAlignment = HorizontalAlignment.Left;
        _sourceButton.Padding = new Thickness(0);
        SemanticTheme.BindBrush(_sourceButton, Button.BackgroundProperty, "TransparentBrush");
        SemanticTheme.BindBrush(_sourceButton, Button.BorderBrushProperty, "TransparentBrush");
        _sourceButton.Content = _source;
        _sourceButton.Click += OnSourceClick;

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        grid.Children.Add(header);
        Grid.SetRow(list, 1);
        grid.Children.Add(list);
        Grid.SetRow(detail, 2);
        grid.Children.Add(detail);
        ShowEmptyDetail();
        return grid;
    }

    private void OnEntriesChanged(object? sender, EventArgs e)
        => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RefreshAsync());

    private void OnEntryActivated(object? sender, Guid blockId)
        => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var item = _items.FirstOrDefault(candidate => candidate.BlockId == blockId);
            if (item is not null) SelectEntry(item);
        });

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        var cancellation = new CancellationTokenSource();
        Interlocked.Exchange(ref _searchDebounceCancellation, cancellation)?.Cancel();
        _ = RefreshAfterSearchDebounceAsync(cancellation);
    }

    private async Task RefreshAfterSearchDebounceAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(120), cancellation.Token);
            await RefreshAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        finally
        {
            Interlocked.CompareExchange(ref _searchDebounceCancellation, null, cancellation);
            cancellation.Dispose();
        }
    }

    private void RebuildGroups(IReadOnlyList<DictionaryEntryItem> entries)
    {
        _groups.Children.Clear();
        var search = _search.Text?.Trim() ?? string.Empty;
        _empty.Text = entries.Count == 0
            ? search.Length == 0 ? "Add entries from Insert." : "No matches."
            : string.Empty;
        _empty.IsVisible = entries.Count == 0;

        foreach (var group in entries.GroupBy(item => item.GroupKey)
                     .OrderBy(group => group.Key == "#" ? 1 : 0)
                     .ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            var arrow = new TextBlock { Width = 20 };
            var entriesPanel = new StackPanel
            {
                Margin = new Thickness(20, 1, 0, 5),
                Spacing = 1
            };
            var section = new GroupSection(group.Key, arrow, entriesPanel);
            var expanded = !_collapsedGroups.Contains(group.Key);
            SetGroupExpanded(section, expanded);

            var headerRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children =
                {
                    arrow,
                    new TextBlock { Text = group.Key, FontWeight = FontWeight.Bold },
                    new TextBlock
                    {
                        Text = $"{group.Count()}",
                        Margin = new Thickness(16, 0, 4, 0),
                        Opacity = 0.65
                    }
                }
            };
            var header = new Button
            {
                Tag = section,
                Content = headerRow,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 3),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            SemanticTheme.BindBrush(header, Button.BackgroundProperty, "TransparentBrush");
            SemanticTheme.BindBrush(header, Button.BorderBrushProperty, "TransparentBrush");
            header.Click += OnGroupClick;

            foreach (var item in group)
            {
                var entryButton = new Button
                {
                    Tag = item,
                    Content = new TextBlock
                    {
                        Text = item.Term,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    },
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0, 3),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                SemanticTheme.BindBrush(entryButton, Button.BackgroundProperty, "TransparentBrush");
                SemanticTheme.BindBrush(entryButton, Button.BorderBrushProperty, "TransparentBrush");
                entryButton.Click += OnEntryClick;
                entriesPanel.Children.Add(entryButton);
            }

            var groupPanel = new StackPanel
            {
                Children = { header, entriesPanel }
            };
            _groups.Children.Add(groupPanel);
        }
    }

    private static void SetGroupExpanded(GroupSection section, bool expanded)
    {
        section.Entries.IsVisible = expanded;
        section.Arrow.Text = expanded ? "▾" : "▸";
    }

    private void OnGroupClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GroupSection section }) return;
        var expanded = !section.Entries.IsVisible;
        if (expanded) _collapsedGroups.Remove(section.Key);
        else _collapsedGroups.Add(section.Key);
        SetGroupExpanded(section, expanded);
        _ = PersistCollapsedGroupsAsync(_collapsedGroups.Order(StringComparer.Ordinal).ToArray());
    }

    private void OnEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DictionaryEntryItem item }) SelectEntry(item);
    }

    private void SelectEntry(DictionaryEntryItem? item)
    {
        _selected = item;
        if (_selected is null) ShowEmptyDetail();
        else
        {
            _term.Text = _selected.Term;
            _source.Text = $"Defined in: {_selected.PageTitle}";
            _definition.Text = string.IsNullOrWhiteSpace(_selected.DefinitionText)
                ? "No definition text yet."
                : _selected.DefinitionText;
            _sourceButton.IsVisible = true;
        }
    }

    private async void OnSourceClick(object? sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        try
        {
            var result = await _context.Documents.ExecuteAsync(
                new SelectPluginPageRequest(_selected.PageNodeId), _context.ShutdownToken);
            if (!result.Succeeded)
            {
                await _context.Interactions.ShowInfoAsync(
                    result.Error ?? "The source page could not be selected.",
                    cancellationToken: _context.ShutdownToken);
                return;
            }

            await _context.Editor.ExecuteAsync(new SendPluginEditorMessageRequest(
                DictionaryEditorProtocol.FocusDefinition.Value,
                DictionaryEditorProtocol.Encode(new DictionaryFocusDefinition(
                    _selected.BlockId, _selected.PageNodeId))), _context.ShutdownToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "focus dictionary source");
        }
    }

    private void ShowEmptyDetail()
    {
        _term.Text = "";
        _source.Text = "Select an entry.";
        _definition.Text = "";
        _sourceButton.IsVisible = false;
    }

    private async Task InitializeAsync()
    {
        try
        {
            var value = await _context.Settings.GetAsync(
                CollapsedGroupsSettingKey,
                _context.ShutdownToken);
            if (!string.IsNullOrWhiteSpace(value))
            {
                foreach (var group in JsonSerializer.Deserialize<string[]>(value) ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(group)) _collapsedGroups.Add(group);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "restore dictionary group state");
        }

        await RefreshCoreAsync();
    }

    private async Task RefreshAsync()
    {
        await _initialization;
        await RefreshCoreAsync();
    }

    private async Task RefreshCoreAsync()
    {
        await _refreshGate.WaitAsync(_context.ShutdownToken);
        try
        {
            var search = _search.Text?.Trim() ?? string.Empty;
            var selectedId = _selected?.BlockId ?? _runtime.SelectedBlockId;
            var entries = _runtime.Entries
                .Where(entry => search.Length == 0
                    || entry.Term.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                    || entry.DefinitionText.Contains(search, StringComparison.CurrentCultureIgnoreCase))
                .Select(entry => new DictionaryEntryItem(entry))
                .ToArray();
            _items.Clear();
            foreach (var item in entries) _items.Add(item);
            RebuildGroups(entries);
            _summary.Text = entries.Length == 0
                ? "No entries"
                : $"{entries.Length} entr{(entries.Length == 1 ? "y" : "ies")}";
            SelectEntry(selectedId is null
                ? null
                : _items.FirstOrDefault(item => item.BlockId == selectedId));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh dictionary panel");
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task PersistCollapsedGroupsAsync(string[] collapsedGroups)
    {
        await _settingsWriteGate.WaitAsync(_context.ShutdownToken);
        try
        {
            await _context.Settings.SetAsync(
                CollapsedGroupsSettingKey,
                JsonSerializer.Serialize(collapsedGroups),
                _context.ShutdownToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "persist dictionary group state");
        }
        finally
        {
            _settingsWriteGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _runtime.EntriesChanged -= OnEntriesChanged;
        _runtime.EntryActivated -= OnEntryActivated;
        _search.TextChanged -= OnSearchChanged;
        _sourceButton.Click -= OnSourceClick;
        Interlocked.Exchange(ref _searchDebounceCancellation, null)?.Cancel();
    }

    private sealed record GroupSection(string Key, TextBlock Arrow, StackPanel Entries);

    private sealed class DictionaryEntryItem(DictionaryEntryReference entry)
    {
        public Guid BlockId => entry.BlockId;
        public Guid PageNodeId => entry.PageNodeId;
        public string Term => entry.Term;
        public string DefinitionText => entry.DefinitionText;
        public string PageTitle => entry.PageTitle;
        public string GroupKey => DictionaryContentIndex.GetGroupKey(Term);
    }
}
