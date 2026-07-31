using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using MERD.Avalonia.Services;

namespace MERD.Avalonia.Views;

public sealed partial class UiCustomizationWindow : Window
{
    private readonly UiThemeService _themeService;
    private readonly UiThemeSnapshot _snapshot;
    private readonly ObservableCollection<UiColorEntry> _entries = [];
    private bool _syncing;
    private bool _committed;
    private bool _restored;

    public UiCustomizationWindow(UiThemeService themeService)
    {
        _themeService = themeService;
        _snapshot = themeService.CaptureSnapshot();
        InitializeComponent();

        LoadColors(themeService.GetCurrentColors());
        ColorList.ItemsSource = _entries;
        if (_entries.Count > 0)
        {
            ColorList.SelectedIndex = 0;
        }
    }

    private UiColorEntry? SelectedEntry => ColorList.SelectedItem as UiColorEntry;

    private void LoadColors(IReadOnlyDictionary<string, string> colors)
    {
        _entries.Clear();
        foreach (var definition in _themeService.ColorDefinitions)
        {
            var value = colors.TryGetValue(definition.Key, out var candidate) ? candidate : "#000000";
            _entries.Add(new UiColorEntry(definition.Key, definition.Label, definition.Group, Color.Parse(value)));
        }
    }

    private void OnColorSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SelectedEntry is not { } entry)
        {
            return;
        }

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
        if (_syncing || SelectedEntry is not { } entry)
        {
            return;
        }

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

        Preview();
    }

    private void OnHexColorLostFocus(object? sender, RoutedEventArgs e) => ApplyHexColor();

    private void OnHexColorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        ApplyHexColor();
        e.Handled = true;
    }

    private void ApplyHexColor()
    {
        if (_syncing || SelectedEntry is not { } entry)
        {
            return;
        }

        if (!UiThemeService.TryNormalizeColor(HexColorBox.Text, out var normalized))
        {
            InvalidColorText.IsVisible = true;
            return;
        }

        var color = Color.Parse(normalized);
        entry.Color = color;
        _syncing = true;
        try
        {
            ThemeColorPicker.Color = color;
            HexColorBox.Text = normalized;
            InvalidColorText.IsVisible = false;
        }
        finally
        {
            _syncing = false;
        }

        Preview();
    }

    private void OnResetAlternativeClick(object? sender, RoutedEventArgs e)
        => ResetTo(MerdUiTheme.Alternative);

    private void OnResetModernClick(object? sender, RoutedEventArgs e)
        => ResetTo(MerdUiTheme.Modern);

    private void ResetTo(MerdUiTheme theme)
    {
        var selectedKey = SelectedEntry?.Key;
        LoadColors(_themeService.GetPresetColors(theme));
        ColorList.ItemsSource = _entries;
        ColorList.SelectedItem = selectedKey is null
            ? _entries.FirstOrDefault()
            : _entries.FirstOrDefault(entry => entry.Key == selectedKey) ?? _entries.FirstOrDefault();
        Preview();
    }

    private void Preview()
        => _themeService.PreviewCustom(ToDictionary());

    private Dictionary<string, string> ToDictionary()
        => _entries.ToDictionary(
            entry => entry.Key,
            entry => UiThemeService.ToHex(entry.Color),
            StringComparer.Ordinal);

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        ApplyHexColor();
        if (InvalidColorText.IsVisible)
        {
            return;
        }

        _themeService.ApplyCustom(ToDictionary(), persist: true);
        _committed = true;
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        RestoreSnapshot();
        Close(false);
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_committed)
        {
            RestoreSnapshot();
        }
    }

    private void RestoreSnapshot()
    {
        if (_restored)
        {
            return;
        }

        _restored = true;
        _themeService.Restore(_snapshot, persist: false);
    }

    private sealed class UiColorEntry : INotifyPropertyChanged
    {
        private Color _color;
        private IBrush _brush;

        public UiColorEntry(string key, string label, string group, Color color)
        {
            Key = key;
            Label = label;
            Group = group;
            _color = color;
            _brush = new SolidColorBrush(color);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Key { get; }
        public string Label { get; }
        public string Group { get; }

        public Color Color
        {
            get => _color;
            set
            {
                if (_color == value)
                {
                    return;
                }

                _color = value;
                Brush = new SolidColorBrush(value);
                OnPropertyChanged();
            }
        }

        public IBrush Brush
        {
            get => _brush;
            private set
            {
                _brush = value;
                OnPropertyChanged();
            }
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
