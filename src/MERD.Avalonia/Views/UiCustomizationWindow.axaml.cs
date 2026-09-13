using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using MERD.Application.Abstractions;
using MERD.Avalonia.Controls;
using MERD.Avalonia.Docking;
using MERD.Avalonia.Services;

namespace MERD.Avalonia.Views;

public sealed partial class UiCustomizationWindow : FixedPanelHostWindow
{
    private const string ColorsPanelId = "colors";
    private readonly UiThemeService _themes;
    private readonly IErrorHandler _errors;
    private readonly ThemeProfile _draft;
    private readonly List<OwnerEntry> _owners = [];
    private bool _syncing;
    private bool _modified;

    public UiCustomizationWindow(
        UiThemeService themes, ProductIdentity identity, IErrorHandler errors, ThemeProfile draft)
    {
        _themes = themes;
        _errors = errors;
        _draft = ThemeProfileStore.Copy(draft, draft.Id, draft.Name);
        InitializeComponent();
        var content = PanelContent ?? throw new PanelHostingContractException("Color editor panel is not configured.");
        PanelHost.AddPanel(new PanelRegistration(
            new PanelInstance(new PanelDefinition(ColorsPanelId, "Color settings"), content, PanelLifetime.External),
            PanelHostingPolicy.Fixed()));
        PanelHost.SelectPanel(ColorsPanelId);
        NameBox.Text = draft.Name;
        BaseBox.ItemsSource = themes.ThemeProfiles.Where(entry => entry.Profile.Id != draft.Id).ToArray();
        BaseBox.SelectedItem = themes.ThemeProfiles.First(entry => entry.Profile.Id == draft.BaseThemeId);
        BuildOwners(identity.DisplayName);
        OwnerList.ItemsSource = _owners;
        OwnerList.SelectedIndex = 0;
    }

    private OwnerEntry? SelectedOwner => OwnerList.SelectedItem as OwnerEntry;
    private ColorEntry? SelectedColor => ColorList.SelectedItem as ColorEntry;
    private string BaseId => (BaseBox.SelectedItem as ThemeProfileEntry)?.Profile.Id
        ?? throw new ThemeContractException("A reset base must be selected.");

    private void BuildOwners(string productName)
    {
        var core = new OwnerEntry(null, productName);
        foreach (var definition in UiThemeService.ColorDefinitions)
            core.Colors.Add(new ColorEntry(definition.Key, definition.Label, CoreSection(definition.Key),
                Color.Parse(_draft.CoreColors[definition.Key]), null));
        _owners.Add(core);
        foreach (var plugin in _themes.PluginThemeTabs)
        {
            var owner = new OwnerEntry(plugin.PluginId, plugin.Title);
            var defaults = _themes.GetPluginBaseColors(BaseId, plugin.PluginId);
            foreach (var section in plugin.Sections)
            foreach (var definition in section.Colors)
            {
                var color = _draft.PluginColors.TryGetValue(plugin.PluginId, out var surfaces)
                    && surfaces.TryGetValue(section.SurfaceId, out var slots)
                    && slots.TryGetValue(definition.Id, out var saved)
                        ? saved : defaults[section.SurfaceId][definition.Id];
                owner.Colors.Add(new ColorEntry(definition.Id, definition.Label, section.Title,
                    Color.Parse(color), section.SurfaceId));
            }
            _owners.Add(owner);
        }
    }

    private static string CoreSection(string key) => key switch
    {
        "CommandBarBrush" or "CommandControlBrush" or "ToolbarGroupSurfaceBrush" or
            "ToolbarGroupBorderBrush" or "ToolbarGroupFooterBrush" or "ChromeTextBrush" => "Toolbar",
        "WorkspaceBrush" or "PageBrush" or "ShadowBrush" or "DefaultHighlightBrush" => "Editor",
        "PanelHeaderBrush" or "PanelBorderBrush" or "PanelDividerBrush" or "PanelTabAccentBrush" => "Panels",
        "SelectionBrush" or "SelectionTextBrush" or "ErrorBrush" or "BusyOverlayBrush" => "Interactions",
        _ => "General UI"
    };

    private void OnOwnerChanged(object? sender, SelectionChangedEventArgs e)
    {
        var owner = SelectedOwner;
        if (owner is null) return;
        SectionList.ItemsSource = owner.Colors.Select(color => color.Section).Distinct(StringComparer.Ordinal).ToArray();
        SectionList.SelectedIndex = 0;
        var resetLabel = $"Reset {owner.Title} colors";
        ResetOwnerButton.Content = resetLabel;
        ToolTip.SetTip(ResetOwnerButton, $"Reset all colors of {owner.Title} to the base theme");
    }

    private void OnSectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SelectedOwner is not { } owner || SectionList.SelectedItem is not string section) return;
        ColorList.ItemsSource = owner.Colors.Where(color => color.Section == section).ToArray();
        ColorList.SelectedIndex = 0;
        PreviewTitle.Text = $"Preview · {section}";
        UpdatePreview();
    }

    private void OnColorSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => RefreshSelectedColor();

    private void RefreshSelectedColor()
    {
        if (SelectedColor is not { } color) return;
        _syncing = true;
        SelectedColorLabel.Text = color.Label;
        HexColorBox.Text = UiThemeService.ToHex(color.Color);
        ThemeColorPicker.Color = color.Color;
        InvalidColorText.IsVisible = false;
        _syncing = false;
        UpdatePreview();
    }

    private void OnThemeColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_syncing || SelectedColor is not { } color) return;
        color.Color = e.NewColor;
        _modified = true;
        _syncing = true;
        HexColorBox.Text = UiThemeService.ToHex(e.NewColor);
        InvalidColorText.IsVisible = false;
        _syncing = false;
        UpdatePreview();
    }

    private void OnHexColorLostFocus(object? sender, RoutedEventArgs e) => ApplyHex();

    private void OnHexColorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplyHex();
        e.Handled = true;
    }

    private void ApplyHex()
    {
        if (_syncing || SelectedColor is not { } color) return;
        if (!UiThemeService.TryNormalizeColor(HexColorBox.Text, out var normalized))
        {
            InvalidColorText.IsVisible = true;
            return;
        }
        color.Color = Color.Parse(normalized);
        _modified = true;
        _syncing = true;
        ThemeColorPicker.Color = color.Color;
        HexColorBox.Text = normalized;
        InvalidColorText.IsVisible = false;
        _syncing = false;
        UpdatePreview();
    }

    private void OnBaseChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_owners.Count == 0 || _modified) return;
        var baseline = _themes.RequireProfile(BaseId).Profile;
        _draft.PluginColors.Clear();
        foreach (var (pluginId, surfaces) in baseline.PluginColors)
            _draft.PluginColors[pluginId] = surfaces.ToDictionary(
                surface => surface.Key,
                surface => new Dictionary<string, string>(surface.Value, StringComparer.Ordinal),
                StringComparer.Ordinal);
        foreach (var owner in _owners)
        {
            var defaults = owner.PluginId is null ? null : _themes.GetPluginBaseColors(BaseId, owner.PluginId);
            foreach (var color in owner.Colors)
                color.Color = Color.Parse(owner.PluginId is null
                    ? baseline.CoreColors[color.Key]
                    : defaults![color.SurfaceId!][color.Key]);
        }
        UpdatePreview();
    }

    private void OnResetColorClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedOwner is not { } owner || SelectedColor is not { } color) return;
        color.Color = Color.Parse(ResetColor(owner, color));
        _modified = true;
        RefreshSelectedColor();
    }

    private void OnResetOwnerClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedOwner is not { } owner) return;
        foreach (var color in owner.Colors) color.Color = Color.Parse(ResetColor(owner, color));
        _modified = true;
        RefreshSelectedColor();
    }

    private string ResetColor(OwnerEntry owner, ColorEntry color)
        => owner.PluginId is null
            ? _themes.RequireProfile(BaseId).Profile.CoreColors[color.Key]
            : _themes.GetPluginBaseColors(BaseId, owner.PluginId)[color.SurfaceId!][color.Key];

    private void UpdatePreview()
    {
        if (SelectedOwner is not { } owner || SectionList.SelectedItem is not string section) return;
        string? Find(string key) => owner.PluginId is null
            ? owner.Colors.FirstOrDefault(color => color.Key == key)?.Hex
            : null;
        var focus = SelectedColor?.Hex ?? "#FFFFFF";
        var background = section switch
        {
            "Toolbar" => Find("ToolbarGroupSurfaceBrush"),
            "Editor" => Find("PageBrush"),
            "Panels" => Find("PanelHeaderBrush"),
            "General UI" => Find("SurfaceBrush"),
            _ => null
        } ?? focus;
        PreviewSurface.Background = new SolidColorBrush(Color.Parse(background));
        PreviewRoleSwatch.Background = new SolidColorBrush(Color.Parse(focus));
        PreviewRoleText.Text = SelectedColor?.Label ?? string.Empty;
        PreviewSurface.BorderBrush = new SolidColorBrush(Color.Parse(
            SelectedColor?.Key is "PanelBorderBrush" or "ControlOutlineBrush" or "ToolbarGroupBorderBrush"
                ? focus
                : _owners[0].Colors.First(color => color.Key == "PanelBorderBrush").Hex));
        PreviewText.Foreground = new SolidColorBrush(Color.Parse(
            SelectedColor?.Key is "TextBrush" or "MutedTextBrush" or "ChromeTextBrush" or "SelectionTextBrush"
                ? focus
                : _owners[0].Colors.First(color => color.Key == "TextBrush").Hex));
        PreviewText.Text = owner.PluginId is null ? $"{section}: example content" : $"{owner.Title}: example content";
        PreviewInput.IsVisible = section is "Editor" or "General UI" || owner.PluginId is not null;
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        ApplyHex();
        if (InvalidColorText.IsVisible) return;
        var core = _owners[0].Colors.ToDictionary(color => color.Key, color => color.Hex, StringComparer.Ordinal);
        var pluginColors = _draft.PluginColors.ToDictionary(
            plugin => plugin.Key,
            plugin => plugin.Value.ToDictionary(
                surface => surface.Key,
                surface => new Dictionary<string, string>(surface.Value, StringComparer.Ordinal),
                StringComparer.Ordinal),
            StringComparer.Ordinal);
        foreach (var owner in _owners.Where(item => item.PluginId is not null))
        {
            if (!pluginColors.TryGetValue(owner.PluginId!, out var surfaces))
                pluginColors[owner.PluginId!] = surfaces = new(StringComparer.Ordinal);
            foreach (var color in owner.Colors)
            {
                if (!surfaces.TryGetValue(color.SurfaceId!, out var slots))
                    surfaces[color.SurfaceId!] = slots = new(StringComparer.Ordinal);
                slots[color.Key] = color.Hex;
            }
        }
        var saved = _draft with
        {
            Name = NameBox.Text?.Trim() ?? string.Empty,
            BaseThemeId = BaseId,
            CoreColors = core,
            PluginColors = pluginColors
        };
        try
        {
            ThemeProfileStore.Validate(saved);
            await _errors.RunAsync("save color theme", async () =>
            {
                await _themes.SaveProfileAndApplyAsync(saved);
                Close(true);
            });
        }
        catch (ThemeValidationException exception)
        {
            ValidationText.Text = exception.Message;
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private sealed record OwnerEntry(string? PluginId, string Title)
    {
        public List<ColorEntry> Colors { get; } = [];
    }

    private sealed class ColorEntry : INotifyPropertyChanged
    {
        private Color _color;
        private readonly SolidColorBrush _brush;
        public ColorEntry(string key, string label, string section, Color color, string? surfaceId)
        {
            Key = key;
            Label = label;
            Section = section;
            SurfaceId = surfaceId;
            _color = color;
            _brush = new SolidColorBrush(color);
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public string Key { get; }
        public string Label { get; }
        public string Section { get; }
        public string? SurfaceId { get; }
        public IBrush Brush => _brush;
        public string Hex => UiThemeService.ToHex(_color);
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
