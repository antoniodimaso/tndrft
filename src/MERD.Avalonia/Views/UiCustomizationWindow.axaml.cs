using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Avalonia.Services;

namespace MERD.Avalonia.Views;

public sealed partial class UiCustomizationWindow : Window
{
    private const string HostTabId = "host";
    private readonly UiThemeService _themeService;
    private readonly UiThemeSnapshot _snapshot;
    private readonly Dictionary<string, ThemeTabState> _tabs = new(StringComparer.Ordinal);
    private readonly ObservableCollection<UiColorEntry> _visibleEntries = [];
    private readonly DispatcherTimer _previewTimer;
    private bool _syncing;
    private bool _committed;
    private bool _restored;
    private UiColorEntry? _pendingPreview;

    public UiCustomizationWindow(UiThemeService themeService, ProductIdentity identity)
    {
        _themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
        ArgumentNullException.ThrowIfNull(identity);
        _snapshot = themeService.CaptureSnapshot();
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _previewTimer.Tick += OnPreviewTimerTick;
        InitializeComponent();
        BuildTabs(identity.DisplayName);
        ColorList.ItemsSource = _visibleEntries;
        ThemeTabs.SelectedIndex = 0;
        SelectTab(HostTabId);
        _themeService.PreviewCustomized(ToCoreDictionary());
    }

    private UiColorEntry? SelectedEntry => ColorList.SelectedItem as UiColorEntry;

    private void BuildTabs(string productName)
    {
        var coreColors = _themeService.GetCustomizedColors();
        var core = new ThemeTabState(HostTabId, productName, null);
        foreach (var definition in UiThemeService.ColorDefinitions)
        {
            if (!coreColors.TryGetValue(definition.Key, out var value))
                throw new ThemeContractException($"The theme palette is missing required color '{definition.Key}'.");
            core.Entries.Add(new UiColorEntry(definition.Key, definition.Label, definition.Group, Color.Parse(value), null, null));
        }
        AddTab(core, "Reset Modern");

        var resolved = _themeService.GetCustomizedPluginColors();
        foreach (var definition in _themeService.PluginThemeTabs)
        {
            var tab = new ThemeTabState(definition.PluginId, definition.Title, definition.PluginId);
            foreach (var section in definition.Sections)
            foreach (var color in section.Colors)
            {
                var value = resolved[definition.PluginId][section.SurfaceId][color.Id];
                tab.Entries.Add(new UiColorEntry(
                    color.Id,
                    color.Label,
                    $"{section.Title} · {color.Group}",
                    Color.Parse(value),
                    definition.PluginId,
                    section.SurfaceId));
            }
            AddTab(tab, "Reset to plugin defaults");
        }
    }

    private void AddTab(ThemeTabState state, string resetLabel)
    {
        _tabs.Add(state.Id, state);
        var title = new TextBlock { Text = state.Title, VerticalAlignment = VerticalAlignment.Center };
        var menuButton = new Button
        {
            Content = "⌄",
            Classes = { "compact-chrome-action" },
            Tag = state.Id
        };
        ToolTip.SetTip(menuButton, resetLabel);
        menuButton.Click += OnTabMenuClick;
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children = { title, menuButton }
        };
        ThemeTabs.Items.Add(new TabItem
        {
            Header = header,
            Tag = state.Id,
            Content = new Border()
        });
    }

    private void OnTabMenuClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tabId } button || !_tabs.TryGetValue(tabId, out var tab)) return;
        var reset = new MenuItem { Header = tab.PluginId is null ? "Reset Modern" : "Reset to plugin defaults" };
        reset.Click += (_, _) => ResetTab(tab);
        var menu = new ContextMenu { Items = { reset } };
        menu.Open(button);
        e.Handled = true;
    }

    private void ResetTab(ThemeTabState tab)
    {
        CancelPendingPreview();
        if (tab.PluginId is null)
        {
            ReplaceColors(tab, UiThemeService.GetModernColors(), null);
            _themeService.PreviewCustomized(ToCoreDictionary());
        }
        else
        {
            _themeService.ResetPluginPreview(tab.PluginId);
            var defaults = _themeService.GetPluginDefaultColors(tab.PluginId);
            foreach (var entry in tab.Entries)
                entry.Color = Color.Parse(defaults[entry.SurfaceId!][entry.Key]);
        }
        RefreshVisibleTab(tab);
    }

    private static void ReplaceColors(
        ThemeTabState tab,
        IReadOnlyDictionary<string, string> colors,
        string? surfaceId)
    {
        foreach (var entry in tab.Entries.Where(entry => surfaceId is null || entry.SurfaceId == surfaceId))
            entry.Color = Color.Parse(colors[entry.Key]);
    }

    private void OnThemeTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        FlushPendingPreview();
        if (ThemeTabs.SelectedItem is TabItem { Tag: string tabId }) SelectTab(tabId);
    }

    private void SelectTab(string tabId)
    {
        if (!_tabs.TryGetValue(tabId, out var tab)) return;
        RefreshVisibleTab(tab);
    }

    private void RefreshVisibleTab(ThemeTabState tab)
    {
        var selectedKey = SelectedEntry?.Key;
        _visibleEntries.Clear();
        foreach (var entry in tab.Entries) _visibleEntries.Add(entry);
        ColorList.SelectedItem = _visibleEntries.FirstOrDefault(entry => entry.Key == selectedKey)
                                 ?? _visibleEntries.FirstOrDefault();
    }

    private void OnColorSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        FlushPendingPreview();
        if (SelectedEntry is not { } entry) return;
        _syncing = true;
        try
        {
            SelectedColorLabel.Text = entry.Label;
            SelectedColorGroup.Text = entry.Group;
            ThemeColorPicker.Color = entry.Color;
            HexColorBox.Text = UiThemeService.ToHex(entry.Color);
            InvalidColorText.IsVisible = false;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnThemeColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_syncing || SelectedEntry is not { } entry || entry.Color == e.NewColor) return;
        entry.Color = e.NewColor;
        _syncing = true;
        try
        {
            HexColorBox.Text = UiThemeService.ToHex(e.NewColor);
            InvalidColorText.IsVisible = false;
        }
        finally
        {
            _syncing = false;
        }
        SchedulePreview(entry);
    }

    private void OnHexColorLostFocus(object? sender, RoutedEventArgs e) => ApplyHexColor();

    private void OnHexColorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplyHexColor();
        e.Handled = true;
    }

    private void ApplyHexColor()
    {
        if (_syncing || SelectedEntry is not { } entry) return;
        if (!UiThemeService.TryNormalizeColor(HexColorBox.Text, out var normalized))
        {
            InvalidColorText.IsVisible = true;
            return;
        }
        entry.Color = Color.Parse(normalized);
        _syncing = true;
        try
        {
            ThemeColorPicker.Color = entry.Color;
            HexColorBox.Text = normalized;
            InvalidColorText.IsVisible = false;
        }
        finally
        {
            _syncing = false;
        }
        SchedulePreview(entry);
    }

    private void SchedulePreview(UiColorEntry entry)
    {
        _pendingPreview = entry;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void OnPreviewTimerTick(object? sender, EventArgs e) => FlushPendingPreview();

    private void FlushPendingPreview()
    {
        _previewTimer.Stop();
        var entry = _pendingPreview;
        _pendingPreview = null;
        if (entry is null) return;
        var color = UiThemeService.ToHex(entry.Color);
        if (entry.PluginId is null) _themeService.PreviewCustomizedColor(entry.Key, color);
        else _themeService.PreviewPluginColor(entry.PluginId, entry.SurfaceId!, entry.Key, color);
    }

    private void CancelPendingPreview()
    {
        _previewTimer.Stop();
        _pendingPreview = null;
    }

    private Dictionary<string, string> ToCoreDictionary()
        => _tabs[HostTabId].Entries.ToDictionary(
            entry => entry.Key,
            entry => UiThemeService.ToHex(entry.Color),
            StringComparer.Ordinal);

    private Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ToPluginDictionary()
        => _tabs.Values.Where(tab => tab.PluginId is not null).ToDictionary(
            tab => tab.PluginId!,
            tab => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>)tab.Entries
                .GroupBy(entry => entry.SurfaceId!, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyDictionary<string, string>)group.ToDictionary(
                        entry => entry.Key,
                        entry => UiThemeService.ToHex(entry.Color),
                        StringComparer.Ordinal),
                    StringComparer.Ordinal),
            StringComparer.Ordinal);

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        ApplyHexColor();
        if (InvalidColorText.IsVisible) return;
        FlushPendingPreview();
        await _themeService.SaveCustomizedAsync(ToCoreDictionary(), ToPluginDictionary(), persist: true);
        _committed = true;
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        CancelPendingPreview();
        RestoreSnapshot();
        Close(false);
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        CancelPendingPreview();
        _previewTimer.Tick -= OnPreviewTimerTick;
        if (!_committed) RestoreSnapshot();
    }

    private void RestoreSnapshot()
    {
        if (_restored) return;
        _restored = true;
        _themeService.Restore(_snapshot);
    }

    private sealed record ThemeTabState(string Id, string Title, string? PluginId)
    {
        public List<UiColorEntry> Entries { get; } = [];
    }

    private sealed class UiColorEntry : INotifyPropertyChanged
    {
        private Color _color;
        private readonly SolidColorBrush _brush;

        public UiColorEntry(
            string key,
            string label,
            string group,
            Color color,
            string? pluginId,
            string? surfaceId)
        {
            Key = key;
            Label = label;
            Group = group;
            PluginId = pluginId;
            SurfaceId = surfaceId;
            _color = color;
            _brush = new SolidColorBrush(color);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        public string Key { get; }
        public string Label { get; }
        public string Group { get; }
        public string? PluginId { get; }
        public string? SurfaceId { get; }
        public IBrush Brush => _brush;

        public Color Color
        {
            get => _color;
            set
            {
                if (_color == value) return;
                _color = value;
                _brush.Color = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Color)));
            }
        }
    }
}
