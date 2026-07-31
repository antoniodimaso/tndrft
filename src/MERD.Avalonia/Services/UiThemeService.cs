using System.Text.Json;
using Avalonia;
using Avalonia.Media;

namespace MERD.Avalonia.Services;

public enum MerdUiTheme
{
    Modern,
    Alternative
}

public sealed class UiThemeService
{
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MERD",
        "ui-settings.json");

    public MerdUiTheme CurrentTheme { get; private set; } = MerdUiTheme.Alternative;

    public void ApplyStoredTheme()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var settings = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(_settingsPath));
                if (TryParseStoredTheme(settings?.Theme, out var theme))
                {
                    Apply(theme, persist: false);
                    return;
                }
            }
        }
        catch
        {
            // Corrupt preferences must not prevent the editor from starting.
        }

        Apply(MerdUiTheme.Alternative, persist: false);
    }

    public void Apply(MerdUiTheme theme, bool persist = true)
    {
        var resources = global::Avalonia.Application.Current?.Resources
            ?? throw new InvalidOperationException("Application resources are not available.");

        var palette = theme == MerdUiTheme.Alternative ? AlternativePalette : ModernPalette;
        foreach (var (key, value) in palette.Brushes)
        {
            resources[key] = new SolidColorBrush(Color.Parse(value));
        }

        var accent = Color.Parse(palette.Brushes["MerdAccentBrush"]);
        resources["SystemAccentColor"] = accent;
        resources["SystemAccentColorLight1"] = accent;
        resources["SystemAccentColorLight2"] = accent;
        resources["SystemAccentColorLight3"] = accent;
        resources["SystemAccentColorDark1"] = accent;
        resources["SystemAccentColorDark2"] = accent;
        resources["SystemAccentColorDark3"] = accent;
        resources["SystemControlHighlightAccentBrush"] = new SolidColorBrush(accent);
        resources["SystemControlForegroundAccentBrush"] = new SolidColorBrush(accent);
        resources["SystemControlBackgroundAccentBrush"] = new SolidColorBrush(accent);

        resources["MerdUiFontFamily"] = new FontFamily(palette.FontFamily);
        resources["MerdControlCornerRadius"] = new CornerRadius(palette.CornerRadius);
        CurrentTheme = theme;

        if (persist)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
                File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new UiSettings(theme.ToString())));
            }
            catch
            {
                // Theme persistence is a convenience; applying the theme must still succeed.
            }
        }
    }

    public static IBrush GetBrush(string key, string fallback)
    {
        var application = global::Avalonia.Application.Current;
        if (application is not null &&
            application.TryGetResource(key, null, out var resource) &&
            resource is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Color.Parse(fallback));
    }

    private static bool TryParseStoredTheme(string? value, out MerdUiTheme theme)
    {
        if (string.Equals(value, "WindowsXp", StringComparison.OrdinalIgnoreCase))
        {
            theme = MerdUiTheme.Alternative;
            return true;
        }

        return Enum.TryParse(value, true, out theme);
    }

    private sealed record UiSettings(string? Theme);
    private sealed record ThemePalette(string FontFamily, double CornerRadius, IReadOnlyDictionary<string, string> Brushes);

    private static readonly ThemePalette AlternativePalette = new(
        "Tahoma, Segoe UI, Arial",
        2,
        new Dictionary<string, string>
        {
            ["MerdWindowBackgroundBrush"] = "#C9CCD1",
            ["MerdTitleBarBrush"] = "#4B4F56",
            ["MerdMenuBrush"] = "#2F3338",
            ["MerdToolbarBrush"] = "#2F3338",
            ["MerdStatusBarBrush"] = "#4B4F56",
            ["MerdSurfaceBrush"] = "#F2F2F2",
            ["MerdSubtleSurfaceBrush"] = "#E4E6E8",
            ["MerdWorkspaceBrush"] = "#C9CCD1",
            ["MerdBorderBrush"] = "#20242A",
            ["MerdStrongBorderBrush"] = "#69717A",
            ["MerdTextBrush"] = "#171717",
            ["MerdMutedTextBrush"] = "#4A4A4A",
            ["MerdChromeTextBrush"] = "#FFFFFF",
            ["MerdAccentBrush"] = "#316AC5",
            ["MerdAccentSubtleBrush"] = "#D6E5FA",
            ["MerdPanelBrush"] = "#4B4F56",
            ["MerdPanelTextBrush"] = "#FFFFFF",
            ["MerdPanelMutedTextBrush"] = "#DDE1E6",
            ["MerdTreeGuideBrush"] = "#AAB0B8",
            ["MerdDialogBackgroundBrush"] = "#D9DBDE",
            ["MerdDialogTextBrush"] = "#171717",
            ["MerdDialogInputBrush"] = "#FFFFFF",
            ["MerdErrorBrush"] = "#B42318"
        });

    private static readonly ThemePalette ModernPalette = new(
        "Inter, Segoe UI, Arial",
        4,
        new Dictionary<string, string>
        {
            ["MerdWindowBackgroundBrush"] = "#F3F3F3",
            ["MerdTitleBarBrush"] = "#F3F3F3",
            ["MerdMenuBrush"] = "#FFFFFF",
            ["MerdToolbarBrush"] = "#FAFAFA",
            ["MerdStatusBarBrush"] = "#FFFFFF",
            ["MerdSurfaceBrush"] = "#FFFFFF",
            ["MerdSubtleSurfaceBrush"] = "#F8F8F8",
            ["MerdWorkspaceBrush"] = "#E1E1E1",
            ["MerdBorderBrush"] = "#D1D1D1",
            ["MerdStrongBorderBrush"] = "#B9B9B9",
            ["MerdTextBrush"] = "#202020",
            ["MerdMutedTextBrush"] = "#666666",
            ["MerdChromeTextBrush"] = "#202020",
            ["MerdAccentBrush"] = "#315F8F",
            ["MerdAccentSubtleBrush"] = "#E8F1FA",
            ["MerdPanelBrush"] = "#FFFFFF",
            ["MerdPanelTextBrush"] = "#202020",
            ["MerdPanelMutedTextBrush"] = "#666666",
            ["MerdTreeGuideBrush"] = "#BFC5CC",
            ["MerdDialogBackgroundBrush"] = "#F3F3F3",
            ["MerdDialogTextBrush"] = "#202020",
            ["MerdDialogInputBrush"] = "#FFFFFF",
            ["MerdErrorBrush"] = "#A4262C"
        });
}
