using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Dictionary;

internal sealed class DictionaryPanel : UserControl, IDisposable
{
    private readonly PluginContext _context;
    private readonly TextBox _search = new() { PlaceholderText = "Search dictionary" };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ListBox _entries = new();
    private readonly TextBlock _term = new() { FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _source = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _definition = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _sourceButton = new();
    private readonly ObservableCollection<DictionaryEntryItem> _items = [];
    private DictionaryEntryItem? _selected;
    private bool _disposed;

    public DictionaryPanel(PluginContext context)
    {
        _context = context;
        _entries.ItemsSource = _items;
        _entries.ItemTemplate = new FuncDataTemplate<DictionaryEntryItem>(
            (item, _) => new TextBlock
            {
                Text = item?.DisplayLabel ?? string.Empty,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 3)
            });
        _entries.SelectionChanged += OnSelectionChanged;
        _search.TextChanged += OnSearchChanged;
        Content = BuildView();
        _context.Documents.Changed += OnChanged;
        _ = RefreshAsync();
    }

    private Grid BuildView()
    {
        var header = new Border
        {
            Padding = new Thickness(8),
            BorderBrush = (IBrush?)this.FindResource("MerdBorderBrush") ?? Brushes.LightGray,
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
        Grid.SetColumn(_summary, 1);
        Grid.SetRow(_search, 1);

        var detail = new Border
        {
            Padding = new Thickness(12, 10),
            BorderBrush = (IBrush?)this.FindResource("MerdBorderBrush") ?? Brushes.LightGray,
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
        _sourceButton.HorizontalAlignment = HorizontalAlignment.Left;
        _sourceButton.Padding = new Thickness(0);
        _sourceButton.Background = Brushes.Transparent;
        _sourceButton.BorderBrush = Brushes.Transparent;
        _sourceButton.Content = _source;
        _sourceButton.Click += OnSourceClick;

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        grid.Children.Add(header);
        Grid.SetRow(_entries, 1);
        grid.Children.Add(_entries);
        Grid.SetRow(detail, 2);
        grid.Children.Add(detail);
        ShowEmptyDetail();
        return grid;
    }

    private void OnChanged(object? sender, PluginDocumentChangedEventArgs e) => _ = RefreshAsync();

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => _ = RefreshAsync();

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _selected = _entries.SelectedItem as DictionaryEntryItem;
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

    private async void OnSourceClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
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

    private async Task RefreshAsync()
    {
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            var search = _search.Text?.Trim() ?? string.Empty;
            var selectedId = _selected?.BlockId;
            var entries = DictionaryContentIndex.Build(snapshot)
                .Where(entry => search.Length == 0
                    || entry.Term.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                    || entry.DefinitionText.Contains(search, StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(entry => entry.Term, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.DocumentOrder)
                .Select(entry => new DictionaryEntryItem(entry))
                .ToArray();
            _items.Clear();
            foreach (var item in entries) _items.Add(item);
            _summary.Text = entries.Length == 0
                ? "No entries"
                : $"{entries.Length} entr{(entries.Length == 1 ? "y" : "ies")}";
            _entries.SelectedItem = selectedId is null
                ? null
                : _items.FirstOrDefault(item => item.BlockId == selectedId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh dictionary panel");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _context.Documents.Changed -= OnChanged;
        _entries.SelectionChanged -= OnSelectionChanged;
        _search.TextChanged -= OnSearchChanged;
        _sourceButton.Click -= OnSourceClick;
    }

    private sealed class DictionaryEntryItem(DictionaryEntryReference entry)
    {
        public Guid BlockId => entry.BlockId;
        public Guid PageNodeId => entry.PageNodeId;
        public string Term => entry.Term;
        public string DefinitionText => entry.DefinitionText;
        public string PageTitle => entry.PageTitle;
        public int DocumentOrder => entry.DocumentOrder;
        public string DisplayLabel => $"{DictionaryContentIndex.GetGroupKey(Term)}  {Term}";
    }
}
