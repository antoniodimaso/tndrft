using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Services;
using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Views;


internal sealed class MainWindowThemeCoordinator : IDisposable
{
    private readonly Window _owner;
    private readonly UiThemeService _themeService;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly PluginUiCoordinator _pluginUi;
    private readonly IErrorHandler _errors;
    private readonly ProductIdentity _identity;
    private readonly DispatcherTimer _editorThemeTimer;
    private bool _disposed;

    public MainWindowThemeCoordinator(
        Window owner,
        UiThemeService themeService,
        NativeWebEditorGateway editorGateway,
        PluginUiCoordinator pluginUi,
        IErrorHandler errors,
        ProductIdentity identity)
    {
        _owner = owner;
        _themeService = themeService;
        _editorGateway = editorGateway;
        _pluginUi = pluginUi;
        _errors = errors;
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        _editorThemeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _editorThemeTimer.Tick += OnEditorThemeTimerTick;
        _themeService.ThemeChanged += OnThemeChanged;
    }

    public void ApplyEditorTheme()
    {
        var palette = UiThemeService.CreateEditorPalette();
        _editorGateway.SetTheme(palette, _themeService.GetResolvedPluginColors());
        _pluginUi.ApplyTheme();
    }

    public async Task HandleChooseThemeClickAsync(object? sender, RoutedEventArgs e)
    {
        var dialog = new ThemeChoiceWindow(_themeService, _identity, _errors);
        await dialog.ShowDialog<bool>(_owner);
    }

    public async Task HandleCustomizeColorsClickAsync(object? sender, RoutedEventArgs e)
        => await ShowCustomizationDialogAsync();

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
        var entry = _themeService.RequireProfile(_themeService.CurrentThemeId);
        var draft = entry.IsBuiltIn
            ? _themeService.CreateProfile(entry.Profile.Id, "Custom theme")
            : entry.Profile;
        var dialog = new UiCustomizationWindow(_themeService, _identity, _errors, draft);
        await dialog.ShowDialog<bool>(_owner);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        void Apply()
        {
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
