using System.Text.Json;
using Avalonia;
using Avalonia.Media;

namespace MERD.Avalonia.Services;

public enum MerdUiTheme
{
    Modern,
    WindowsXp
}

public sealed class UiThemeService
{
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MERD",
        "ui-settings.json");

    public MerdUiTheme CurrentTheme { get; private set; } = MerdUiTheme.WindowsXp;

    public void ApplyStoredTheme()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var settings = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(_settingsPath));
                if (settings?.Theme is not null && Enum.TryParse<MerdUiTheme>(settings.Theme, true, out var theme))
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

        Apply(MerdUiTheme.WindowsXp, persist: false);
    }

    public void Apply(MerdUiTheme theme, bool persist = true)
    {
        var resources = global::Avalonia.Application.Current?.Resources
            ?? throw new InvalidOperationException("Application resources are not available.");

        var palette = theme == MerdUiTheme.WindowsXp ? ClassicPalette : ModernPalette;
        foreach (var (key, value) in palette.Brushes)
        {
            resources[key] = new SolidColorBrush(Color.Parse(value));
        }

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

    private sealed record UiSettings(string? Theme);
    private sealed record ThemePalette(string FontFamily, double CornerRadius, IReadOnlyDictionary<string, string> Brushes);

    private static readonly ThemePalette ClassicPalette = new(
        "Tahoma, Segoe UI, Arial",
        2,
        new Dictionary<string, string>
        {
            ["MerdWindowBackgroundBrush"] = "#ECE9D8",
            ["MerdSurfaceBrush"] = "#F4F1E5",
            ["MerdSubtleSurfaceBrush"] = "#F8F6EC",
            ["MerdToolbarBrush"] = "#ECE9D8",
            ["MerdWorkspaceBrush"] = "#303030",
            ["MerdBorderBrush"] = "#ACA899",
            ["MerdStrongBorderBrush"] = "#7F9DB9",
            ["MerdTextBrush"] = "#101010",
            ["MerdMutedTextBrush"] = "#4B4B4B",
            ["MerdAccentBrush"] = "#316AC5",
            ["MerdAccentSubtleBrush"] = "#D6E5FA",
            ["MerdPanelBrush"] = "#44484F",
            ["MerdPanelTextBrush"] = "#FFFFFF",
            ["MerdPanelMutedTextBrush"] = "#D6D9DE",
            ["MerdTreeGuideBrush"] = "#A7ADB5",
            ["MerdDialogBackgroundBrush"] = "#ECE9D8",
            ["MerdDialogTextBrush"] = "#101010",
            ["MerdDialogInputBrush"] = "#FFFFFF",
            ["MerdErrorBrush"] = "#B42318"
        });

    private static readonly ThemePalette ModernPalette = new(
        "Inter, Segoe UI, Arial",
        4,
        new Dictionary<string, string>
        {
            ["MerdWindowBackgroundBrush"] = "#F3F3F3",
            ["MerdSurfaceBrush"] = "#FFFFFF",
            ["MerdSubtleSurfaceBrush"] = "#F8F8F8",
            ["MerdToolbarBrush"] = "#FAFAFA",
            ["MerdWorkspaceBrush"] = "#303030",
            ["MerdBorderBrush"] = "#D1D1D1",
            ["MerdStrongBorderBrush"] = "#B9B9B9",
            ["MerdTextBrush"] = "#202020",
            ["MerdMutedTextBrush"] = "#666666",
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
