using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;

namespace MERD.Avalonia.Views;

/// <summary>Owns theme selection, editor palette propagation, and customization dialogs.</summary>
internal sealed class MainWindowThemeCoordinator : IDisposable
{
    private readonly Window _owner;
    private readonly UiThemeService _themeService;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly PluginUiCoordinator _pluginUi;
    private readonly MenuItem _modernThemeMenuItem;
    private readonly MenuItem _customizedThemeMenuItem;
    private readonly DispatcherTimer _editorThemeTimer;
    private bool _disposed;

    public MainWindowThemeCoordinator(
        Window owner,
        UiThemeService themeService,
        NativeWebEditorGateway editorGateway,
        PluginUiCoordinator pluginUi,
        MenuItem modernThemeMenuItem,
        MenuItem customizedThemeMenuItem)
    {
        _owner = owner;
        _themeService = themeService;
        _editorGateway = editorGateway;
        _pluginUi = pluginUi;
        _modernThemeMenuItem = modernThemeMenuItem;
        _customizedThemeMenuItem = customizedThemeMenuItem;
        _editorThemeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _editorThemeTimer.Tick += OnEditorThemeTimerTick;
        _themeService.ThemeChanged += OnThemeChanged;
    }

    public void Initialize()
        => UpdateThemeMenuHeaders();

    public void ApplyEditorTheme()
    {
        var palette = UiThemeService.CreateEditorPalette();
        _editorGateway.SetTheme(palette);
        _pluginUi.ApplyTheme(palette);
    }

    public void HandleModernThemeClick(object? sender, RoutedEventArgs e)
    {
        _themeService.Apply(MerdUiTheme.Modern);
        UpdateThemeMenuHeaders();
    }

    public async Task HandleCustomizedThemeClickAsync(object? sender, RoutedEventArgs e)
    {
        if (_themeService.HasCustomizedPalette)
        {
            _themeService.Apply(MerdUiTheme.Customized);
            UpdateThemeMenuHeaders();
            return;
        }

        await ShowCustomizationDialogAsync();
    }

    public async Task HandleCustomizeColorsClickAsync(object? sender, RoutedEventArgs e)
        => await ShowCustomizationDialogAsync();

    public void UpdateThemeMenuHeaders()
    {
        _modernThemeMenuItem.Header = _themeService.CurrentTheme == MerdUiTheme.Modern
            ? "âœ“ Modern"
            : "Modern";
        _customizedThemeMenuItem.Header = _themeService.CurrentTheme == MerdUiTheme.Customized
            ? "âœ“ Customized"
            : "Customized";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _editorThemeTimer.Stop();
        _editorThemeTimer.Tick -= OnEditorThemeTimerTick;
        _themeService.ThemeChanged -= OnThemeChanged;
    }

    private async Task ShowCustomizationDialogAsync()
    {
        var dialog = new UiCustomizationWindow(_themeService);
        await dialog.ShowDialog<bool>(_owner);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        void Apply()
        {
            UpdateThemeMenuHeaders();
            _editorThemeTimer.Stop();
            _editorThemeTimer.Start();
        }

        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    private void OnEditorThemeTimerTick(object? sender, EventArgs e)
    {
        _editorThemeTimer.Stop();
        ApplyEditorTheme();
    }
}
