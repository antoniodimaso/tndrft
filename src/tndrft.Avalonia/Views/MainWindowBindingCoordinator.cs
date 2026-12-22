using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using tndrft.Presentation.ViewModels;
using tndrft.Avalonia.Services;

namespace tndrft.Avalonia.Views;


internal sealed class MainWindowBindingCoordinator : IDisposable
{
    private readonly MainWindowViewModel _viewModel;
    private readonly ComboBox _paragraphRoleBox;
    private readonly ComboBox _fontFamilyBox;
    private readonly ComboBox _fontSizeBox;
    private readonly ColorView _textColorPicker;
    private readonly Border _textColorSwatch;
    private readonly ColorView _highlightColorPicker;
    private readonly Border _highlightColorSwatch;
    private readonly ComboBox _zoomBox;
    private readonly Action _refreshCommandStates;
    private bool _syncingToolbar = true;
    private bool _colorPickersReady;
    private bool _disposed;

    public MainWindowBindingCoordinator(
        MainWindowViewModel viewModel,
        ComboBox paragraphRoleBox,
        ComboBox fontFamilyBox,
        ComboBox fontSizeBox,
        ColorView textColorPicker,
        Border textColorSwatch,
        ColorView highlightColorPicker,
        Border highlightColorSwatch,
        ComboBox zoomBox,
        Action refreshCommandStates)
    {
        _viewModel = viewModel;
        _paragraphRoleBox = paragraphRoleBox;
        _fontFamilyBox = fontFamilyBox;
        _fontSizeBox = fontSizeBox;
        _textColorPicker = textColorPicker;
        _textColorSwatch = textColorSwatch;
        _highlightColorPicker = highlightColorPicker;
        _highlightColorSwatch = highlightColorSwatch;
        _zoomBox = zoomBox;
        _refreshCommandStates = refreshCommandStates;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public void Initialize()
    {
        SyncToolbarFromViewModel();
        _colorPickersReady = true;
    }

    public void HandleViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        => OnViewModelPropertyChanged(sender, e);

    public void HandleParagraphRoleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && _paragraphRoleBox.SelectedItem is ParagraphRoleOption option)
        {
            _viewModel.SetParagraphRole(option.Role);
        }
    }

    public void HandleFontFamilyChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && _fontFamilyBox.SelectedItem is string value)
        {
            _viewModel.SetFontFamily(value);
        }
    }

    public void HandleFontSizeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && _fontSizeBox.SelectedItem is double value)
        {
            _viewModel.SetFontSize(value);
        }
    }

    public void CommitFontFamilyText()
    {
        var value = _fontFamilyBox.Text?.Trim();
        if (_syncingToolbar || string.IsNullOrWhiteSpace(value)
            || string.Equals(value, _viewModel.SelectedFontFamily, StringComparison.Ordinal)) return;
        _viewModel.SetFontFamily(value);
    }

    public void CommitFontSizeText()
    {
        if (_syncingToolbar) return;
        var text = _fontSizeBox.Text?.Trim();
        if (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture, out var value)
            && !double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value)) return;
        if (value <= 0 || value >= 10_000 || value == _viewModel.SelectedFontSize) return;
        _viewModel.SetFontSize(value);
    }

    public void HandleTextColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_colorPickersReady && !_syncingToolbar)
        {
            _textColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(e.NewColor);
            _viewModel.SetTextColor(ToCssColor(e.NewColor));
        }
    }

    public void HandleHighlightColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_colorPickersReady && !_syncingToolbar)
        {
            _highlightColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(e.NewColor);
            _viewModel.SetHighlight(ToCssColor(e.NewColor));
        }
    }

    public void ClearHighlight()
        => _viewModel.SetHighlight(null);

    public void HandleZoomSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && _zoomBox.SelectedItem is double zoom)
        {
            _viewModel.SetZoom(zoom);
        }
    }

    public void SyncToolbarFromViewModel()
    {
        _syncingToolbar = true;
        try
        {
            _paragraphRoleBox.SelectedItem = _viewModel.ParagraphRoles
                .FirstOrDefault(option => option.Role == _viewModel.SelectedParagraphRole);
            _fontFamilyBox.SelectedItem = _viewModel.SelectedFontFamily is { } fontFamily
                && _viewModel.FontFamilies.Contains(fontFamily, StringComparer.Ordinal)
                ? fontFamily
                : null;
            _fontFamilyBox.Text = _viewModel.SelectedFontFamily ?? string.Empty;
            _fontSizeBox.SelectedItem = _viewModel.SelectedFontSize is { } fontSize
                && _viewModel.FontSizes.Contains(fontSize)
                ? fontSize
                : null;
            _fontSizeBox.Text = _viewModel.SelectedFontSize?.ToString(
                "0.##", System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
            if (TryParseCssColor(_viewModel.SelectedTextColor, out var textColor))
            {
                _textColorPicker.Color = textColor;
                _textColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(textColor);
            }
            else _textColorSwatch.Background = UiThemeService.GetBrush("TransparentBrush");

            if (TryParseCssColor(_viewModel.SelectedHighlightColor, out var highlightColor))
            {
                _highlightColorPicker.Color = highlightColor;
                _highlightColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(highlightColor);
            }
            else _highlightColorSwatch.Background = UiThemeService.GetBrush("TransparentBrush");

            _zoomBox.SelectedItem = _viewModel.ZoomPercent;
        }
        finally
        {
            _syncingToolbar = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var updatesToolbar = e.PropertyName is nameof(MainWindowViewModel.SelectedParagraphRole)
            or nameof(MainWindowViewModel.SelectedFontFamily)
            or nameof(MainWindowViewModel.SelectedFontSize)
            or nameof(MainWindowViewModel.SelectedTextColor)
            or nameof(MainWindowViewModel.SelectedHighlightColor)
            or nameof(MainWindowViewModel.ZoomPercent);

        void Refresh()
        {
            if (updatesToolbar) SyncToolbarFromViewModel();
            _refreshCommandStates();
        }

        if (Dispatcher.UIThread.CheckAccess()) Refresh();
        else Dispatcher.UIThread.Post(Refresh);
    }

    private static string ToCssColor(global::Avalonia.Media.Color color)
        => FormattableString.Invariant($"#{color.R:X2}{color.G:X2}{color.B:X2}");

    private static bool TryParseCssColor(string? value, out global::Avalonia.Media.Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var hex = value.Trim().TrimStart('#');
        if (hex.Length != 6 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var rgb))
        {
            return false;
        }

        color = global::Avalonia.Media.Color.FromRgb(
            (byte)((rgb >> 16) & 0xFF),
            (byte)((rgb >> 8) & 0xFF),
            (byte)(rgb & 0xFF));
        return true;
    }
}
