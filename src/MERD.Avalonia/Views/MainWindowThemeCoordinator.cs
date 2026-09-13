using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Views;


internal sealed class MainWindowThemeCoordinator : IDisposable
{
    private readonly Window _owner;
    private readonly UiThemeService _themeService;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly PluginUiCoordinator _pluginUi;
    private readonly IErrorHandler _errors;
    private readonly MenuItem _modernThemeMenuItem;
    private readonly MenuItem _blueThemeMenuItem;
    private readonly MenuItem _customizedThemeMenuItem;
    private readonly ProductIdentity _identity;
    private readonly DispatcherTimer _editorThemeTimer;
    private bool _disposed;

    public MainWindowThemeCoordinator(
        Window owner,
        UiThemeService themeService,
        NativeWebEditorGateway editorGateway,
        PluginUiCoordinator pluginUi,
        IErrorHandler errors,
        ProductIdentity identity,
        MenuItem modernThemeMenuItem,
        MenuItem blueThemeMenuItem,
        MenuItem customizedThemeMenuItem)
    {
        _owner = owner;
        _themeService = themeService;
        _editorGateway = editorGateway;
        _pluginUi = pluginUi;
        _errors = errors;
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        _modernThemeMenuItem = modernThemeMenuItem;
        _blueThemeMenuItem = blueThemeMenuItem;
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
        _editorGateway.SetTheme(palette, _themeService.GetResolvedPluginColors());
        _pluginUi.ApplyTheme();
    }

    public Task HandleModernThemeClickAsync(object? sender, RoutedEventArgs e)
    {
        return _errors.RunAsync("apply the Modern theme", async () =>
        {
            await _themeService.ApplyAsync(UiTheme.Modern).ConfigureAwait(true);
            UpdateThemeMenuHeaders();
        });
    }

    public Task HandleBlueThemeClickAsync(object? sender, RoutedEventArgs e)
    {
        return _errors.RunAsync("apply the Blue theme", async () =>
        {
            await _themeService.ApplyAsync(UiTheme.Blue).ConfigureAwait(true);
            UpdateThemeMenuHeaders();
        });
    }

    public async Task HandleCustomizedThemeClickAsync(object? sender, RoutedEventArgs e)
    {
        if (_themeService.HasCustomizedPalette)
        {
            await _errors.RunAsync("apply the Customized theme", async () =>
            {
                await _themeService.ApplyAsync(UiTheme.Customized).ConfigureAwait(true);
                UpdateThemeMenuHeaders();
            }).ConfigureAwait(true);
            return;
        }

        await ShowCustomizationDialogAsync();
    }

    public async Task HandleCustomizeColorsClickAsync(object? sender, RoutedEventArgs e)
        => await ShowCustomizationDialogAsync();

    public void UpdateThemeMenuHeaders()
    {
        _modernThemeMenuItem.Header = _themeService.CurrentTheme == UiTheme.Modern
            ? "✓ Modern"
            : "Modern";
        _blueThemeMenuItem.Header = _themeService.CurrentTheme == UiTheme.Blue
            ? "✓ Blue"
            : "Blue";
        _customizedThemeMenuItem.Header = _themeService.CurrentTheme == UiTheme.Customized
            ? "✓ Customized"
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
        var dialog = new UiCustomizationWindow(_themeService, _identity);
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
