using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.Plugin.Dictionary;

internal sealed class DictionaryPanel : UserControl, IDisposable
{
    private const string CollapsedGroupsSettingKey = "ui.collapsed-groups.v1";
    private readonly PluginContext _context;
    private readonly DictionaryRuntime _runtime;
    private readonly PanelSearchHeader _header = new("Dictionary", "Search dictionary");
    private readonly ListBox _list = new();
    private readonly PanelEmptyState _empty = new();
    private readonly TextBlock _term = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _source = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _definition = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _sourceButton = new();
    private readonly DictionaryListModel _listModel = new();
    private readonly HashSet<string> _collapsedGroups = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _settingsWriteGate = new(1, 1);
    private readonly object _refreshRequestGate = new();
    private CancellationTokenSource? _searchDebounceCancellation;
    private Task _initialization = Task.CompletedTask;
    private DictionaryEntryRow? _selected;
    private Task? _refreshLoop;
    private long _refreshRequestVersion;
    private bool _disposed;

    public DictionaryPanel(PluginContext context, DictionaryRuntime runtime)
    {
        _context = context;
        _runtime = runtime;
        _header.SearchBox.TextChanged += OnSearchChanged;
        Content = BuildView();
        _runtime.EntriesChanged += OnEntriesChanged;
        _runtime.EntryActivated += OnEntryActivated;
        _initialization = InitializeAsync();
    }

    private Grid BuildView()
    {
        SemanticTheme.BindBrush(_source, TextBlock.ForegroundProperty, "SelectionBrush");
        SemanticTheme.BindRequired(_term, TextBlock.FontSizeProperty, PluginSemanticResources.SectionTitleFontSize);
        _list.ItemsSource = _listModel.Rows;
        _list.ItemTemplate = new FuncDataTemplate<DictionaryListRow>(CreateListRow);

        var list = new Grid();
        list.Children.Add(_list);
        list.Children.Add(_empty);

        var detailContent = new StackPanel
        {
            Children =
            {
                _term,
                _sourceButton,
                _definition
            }
        };
        SemanticTheme.BindRequired(
            detailContent, StackPanel.SpacingProperty, PluginSemanticResources.SectionSpacing);
        var detail = new Border { Child = detailContent };
        SemanticTheme.BindRequired(detail, Border.PaddingProperty, PluginSemanticResources.DetailPadding);
        _sourceButton.HorizontalAlignment = HorizontalAlignment.Left;
        _sourceButton.Padding = new Thickness(0);
        SemanticTheme.BindBrush(_sourceButton, Button.BackgroundProperty, "TransparentBrush");
        SemanticTheme.BindBrush(_sourceButton, Button.BorderBrushProperty, "TransparentBrush");
        _sourceButton.Content = _source;
        _sourceButton.Click += OnSourceClick;

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        grid.Children.Add(_header);
        var headerDivider = new PanelDivider();
        Grid.SetRow(headerDivider, 1);
        grid.Children.Add(headerDivider);
        Grid.SetRow(list, 2);
        grid.Children.Add(list);
        var detailDivider = new PanelDivider();
        Grid.SetRow(detailDivider, 3);
        grid.Children.Add(detailDivider);
        Grid.SetRow(detail, 4);
        grid.Children.Add(detail);
        ShowEmptyDetail();
        return grid;
    }

    private void OnEntriesChanged(object? sender, EventArgs e)
        => Avalonia.Threading.Dispatcher.UIThread.Post(QueueRefresh);

    private void OnEntryActivated(object? sender, Guid blockId)
        => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var item = _listModel.FindEntry(blockId);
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
            QueueRefresh();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        finally
        {
            Interlocked.CompareExchange(ref _searchDebounceCancellation, null, cancellation);
            cancellation.Dispose();
        }
    }

    private Button CreateListRow(DictionaryListRow row, INameScope scope)
    {
        _ = scope;
        if (row is DictionaryGroupRow group)
        {
            var arrow = new TextBlock { Text = _collapsedGroups.Contains(group.GroupKey) ? "▸" : "▾" };
            SemanticTheme.BindRequired(arrow, TextBlock.WidthProperty, PluginSemanticResources.ListIndent);
            var label = new TextBlock { FontWeight = FontWeight.Bold };
            label.Bind(TextBlock.TextProperty, new Binding(nameof(DictionaryGroupRow.Label)) { Source = group });
            var count = new TextBlock { Opacity = 0.65 };
            count.Bind(TextBlock.TextProperty, new Binding(nameof(DictionaryGroupRow.Count)) { Source = group });
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { arrow, label, count }
            };
            SemanticTheme.BindRequired(
                content, StackPanel.SpacingProperty, PluginSemanticResources.CompactSpacing);
            var button = new Button
            {
                Tag = group,
                Content = content,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            SemanticTheme.BindRequired(button, Button.PaddingProperty, PluginSemanticResources.CompactPadding);
            SemanticTheme.BindBrush(button, Button.BackgroundProperty, "TransparentBrush");
            SemanticTheme.BindBrush(button, Button.BorderBrushProperty, "TransparentBrush");
            button.Click += OnGroupClick;
            return button;
        }

        var entry = (DictionaryEntryRow)row;
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        text.Bind(TextBlock.TextProperty, new Binding(nameof(DictionaryEntryRow.Term)) { Source = entry });
        var entryButton = new Button
        {
            Tag = entry,
            Content = text,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        SemanticTheme.BindRequired(
            entryButton, Button.PaddingProperty, PluginSemanticResources.IndentedItemPadding);
        SemanticTheme.BindBrush(entryButton, Button.BackgroundProperty, "TransparentBrush");
        SemanticTheme.BindBrush(entryButton, Button.BorderBrushProperty, "TransparentBrush");
        entryButton.Click += OnEntryClick;
        return entryButton;
    }

    private void OnGroupClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DictionaryGroupRow group }) return;
        if (!_collapsedGroups.Remove(group.GroupKey)) _collapsedGroups.Add(group.GroupKey);
        QueueRefresh();
        _ = PersistCollapsedGroupsAsync(_collapsedGroups.Order(StringComparer.Ordinal).ToArray());
    }

    private void OnEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DictionaryEntryRow item }) SelectEntry(item);
    }

    private void SelectEntry(DictionaryEntryRow? item)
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

    private void QueueRefresh()
    {
        lock (_refreshRequestGate)
        {
            _refreshRequestVersion++;
            if (_refreshLoop is null || _refreshLoop.IsCompleted)
                _refreshLoop = RunRefreshLoopAsync();
        }
    }

    private async Task RunRefreshLoopAsync()
    {
        await _initialization;
        while (!_disposed)
        {
            long version;
            lock (_refreshRequestGate) version = _refreshRequestVersion;
            await RefreshCoreAsync();
            lock (_refreshRequestGate)
            {
                if (version == _refreshRequestVersion) return;
            }
        }
    }

    private Task RefreshCoreAsync()
    {
        try
        {
            var search = _header.SearchBox.Text?.Trim() ?? string.Empty;
            var selectedId = _selected?.BlockId ?? _runtime.SelectedBlockId;
            var allEntries = _runtime.Entries.ToArray();
            var visibleIds = allEntries
                .Where(entry => search.Length == 0
                    || entry.Term.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                    || entry.DefinitionText.Contains(search, StringComparison.CurrentCultureIgnoreCase))
                .Select(entry => entry.BlockId)
                .ToHashSet();
            _listModel.Reconcile(allEntries, visibleIds, _collapsedGroups);
            _empty.Text = visibleIds.Count == 0
                ? search.Length == 0 ? "Add entries from Insert." : "No matches."
                : string.Empty;
            _empty.IsVisible = visibleIds.Count == 0;
            _header.Summary.Text = visibleIds.Count == 0
                ? "No entries"
                : $"{visibleIds.Count} entr{(visibleIds.Count == 1 ? "y" : "ies")}";
            SelectEntry(selectedId is null ? null : _listModel.FindEntry(selectedId.Value));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh dictionary panel");
        }
        return Task.CompletedTask;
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
        _header.SearchBox.TextChanged -= OnSearchChanged;
        _sourceButton.Click -= OnSourceClick;
        Interlocked.Exchange(ref _searchDebounceCancellation, null)?.Cancel();
    }

}
