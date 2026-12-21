using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Controls;
using tndrft.Avalonia.Docking;
using tndrft.Avalonia.Services;

namespace tndrft.Avalonia.Views;

public sealed partial class ThemeChoiceWindow : FixedPanelHostWindow
{
    private const string ThemesPanelId = "themes";
    private static readonly FilePickerFileType ThemeFiles = new("Color themes") { Patterns = ["*.json"] };
    private readonly UiThemeService _themes;
    private readonly ProductIdentity _identity;
    private readonly IErrorHandler _errors;
    private string? _pendingDeleteId;

    public ThemeChoiceWindow(
        UiThemeService themes, ProductIdentity identity, IErrorHandler errors)
    {
        _themes = themes;
        _identity = identity;
        _errors = errors;
        InitializeComponent();
        var content = PanelContent ?? throw new PanelHostingContractException("Theme list panel is not configured.");
        PanelHost.AddPanel(new PanelRegistration(
            new PanelInstance(new PanelDefinition(ThemesPanelId, "Color themes"), content, PanelLifetime.External),
            PanelHostingPolicy.Fixed()));
        PanelHost.SelectPanel(ThemesPanelId);
        Refresh(themes.CurrentThemeId);
    }

    private ThemeProfileEntry? Selected => ThemeList.SelectedItem as ThemeProfileEntry;

    private void Refresh(string? selectedId)
    {
        ThemeList.ItemsSource = _themes.ThemeProfiles;
        ThemeList.SelectedItem = _themes.ThemeProfiles.FirstOrDefault(entry => entry.Profile.Id == selectedId);
        UpdateSelection();
    }

    private void OnThemeSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        if (_pendingDeleteId != Selected?.Profile.Id) _pendingDeleteId = null;
        EditButton.IsEnabled = Selected is { IsBuiltIn: false };
        DeleteButton.IsEnabled = Selected is { IsBuiltIn: false };
        DuplicateButton.IsEnabled = Selected is not null;
        ExportButton.IsEnabled = Selected is not null;
        SelectionText.Text = Selected is null ? "Select a theme." :
            Selected.Profile.Id == _themes.CurrentThemeId ? "Currently active" : "Press Apply to activate this theme.";
    }

    private async void OnNewClick(object? sender, RoutedEventArgs e)
    {
        var draft = _themes.CreateProfile(ThemeProfileStore.ClassicId, "Custom theme");
        await EditAsync(draft);
    }

    private async void OnEditClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is { IsBuiltIn: false } entry) await EditAsync(entry.Profile);
    }

    private async Task EditAsync(ThemeProfile profile)
    {
        var dialog = new UiCustomizationWindow(_themes, _identity, _errors, profile);
        if (await dialog.ShowDialog<bool>(this)) Refresh(profile.Id);
    }

    private async void OnDuplicateClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry) return;
        var name = $"Copy of {entry.Profile.Name}";
        var draft = _themes.CreateProfile(entry.Profile.Id, name[..Math.Min(80, name.Length)]);
        await EditAsync(draft);
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { IsBuiltIn: false } entry) return;
        if (_pendingDeleteId != entry.Profile.Id)
        {
            _pendingDeleteId = entry.Profile.Id;
            SelectionText.Text = entry.Profile.Id == _themes.CurrentThemeId
                ? $"Click Delete again to remove '{entry.Profile.Name}' and activate Classic."
                : $"Click Delete again to remove '{entry.Profile.Name}'.";
            return;
        }
        _pendingDeleteId = null;
        await _errors.RunAsync("delete theme", async () =>
        {
            await _themes.DeleteProfileAsync(entry.Profile.Id);
            Refresh(_themes.CurrentThemeId);
        });
    }

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import color theme", FileTypeFilter = [ThemeFiles], AllowMultiple = false
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is null) return;
        await _errors.RunAsync("import theme", async () =>
        {
            try
            {
                var result = await _themes.ImportProfileAsync(path);
                Refresh(result.Profile.Id);
                if (result.MissingBaseId is not null)
                    SelectionText.Text = $"Base '{result.MissingBaseId}' was unavailable. Colors were preserved; resets now use Classic.";
            }
            catch (ThemeValidationException exception)
            {
                SelectionText.Text = $"Import rejected: {exception.Message}";
            }
        });
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export color theme", SuggestedFileName = $"{entry.Profile.Name}.json",
            DefaultExtension = "json", FileTypeChoices = [ThemeFiles], ShowOverwritePrompt = true
        });
        var path = file?.TryGetLocalPath();
        if (path is null) return;
        await _errors.RunAsync("export theme", () => _themes.ExportProfileAsync(entry.Profile.Id, path));
    }

    private async void OnApplyClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry) return;
        await _errors.RunAsync("apply theme", async () =>
        {
            await _themes.ApplyProfileAsync(entry.Profile.Id);
            Close(true);
        });
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
