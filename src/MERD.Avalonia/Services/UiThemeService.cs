using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MERD.Avalonia.Services;

public enum MerdUiTheme
{
    Modern,
    Alternative,
    Custom
}

public sealed record UiColorDefinition(string Key, string Label, string Group);

public sealed record UiThemeSnapshot(
    MerdUiTheme Theme,
    IReadOnlyDictionary<string, string> Colors,
    string FontFamily,
    double CornerRadius);

public sealed class UiThemeService
{
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MERD",
        "ui-settings.json");

    public event EventHandler? ThemeChanged;

    public MerdUiTheme CurrentTheme { get; private set; } = MerdUiTheme.Alternative;

    public IReadOnlyList<UiColorDefinition> ColorDefinitions => Definitions;

    public void ApplyStoredTheme()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var settings = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(_settingsPath));
                if (settings is not null && TryParseStoredTheme(settings.Theme, out var theme))
                {
                    if (theme == MerdUiTheme.Custom && settings.Colors is { Count: > 0 })
                    {
                        ApplyCustom(
                            settings.Colors,
                            persist: false,
                            settings.FontFamily,
                            settings.CornerRadius);
                        return;
                    }

                    if (theme is MerdUiTheme.Modern or MerdUiTheme.Alternative)
                    {
                        Apply(theme, persist: false);
                        return;
                    }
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
        if (theme == MerdUiTheme.Custom)
        {
            throw new ArgumentException("Use ApplyCustom for a custom palette.", nameof(theme));
        }

        var palette = theme == MerdUiTheme.Alternative ? AlternativePalette : ModernPalette;
        ApplyPalette(palette.Brushes, palette.FontFamily, palette.CornerRadius);
        CurrentTheme = theme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);

        if (persist)
        {
            Persist(new UiSettings
            {
                Theme = theme.ToString(),
                FontFamily = palette.FontFamily,
                CornerRadius = palette.CornerRadius
            });
        }
    }

    public void ApplyCustom(
        IReadOnlyDictionary<string, string> colors,
        bool persist = true,
        string? fontFamily = null,
        double? cornerRadius = null)
    {
        var merged = GetCurrentColors().ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        foreach (var definition in Definitions)
        {
            if (colors.TryGetValue(definition.Key, out var value) && TryNormalizeColor(value, out var normalized))
            {
                merged[definition.Key] = normalized;
            }
        }

        var effectiveFont = string.IsNullOrWhiteSpace(fontFamily) ? GetCurrentFontFamily() : fontFamily.Trim();
        var effectiveCorner = cornerRadius ?? GetCurrentCornerRadius();
        ApplyPalette(merged, effectiveFont, effectiveCorner);
        CurrentTheme = MerdUiTheme.Custom;
        ThemeChanged?.Invoke(this, EventArgs.Empty);

        if (persist)
        {
            Persist(new UiSettings
            {
                Theme = MerdUiTheme.Custom.ToString(),
                Colors = merged,
                FontFamily = effectiveFont,
                CornerRadius = effectiveCorner
            });
        }
    }

    public void PreviewCustom(IReadOnlyDictionary<string, string> colors)
        => ApplyCustom(colors, persist: false);

    public void PreviewCustomColor(string key, string color)
    {
        if (!Definitions.Any(definition => string.Equals(definition.Key, key, StringComparison.Ordinal)) ||
            !TryNormalizeColor(color, out var normalized))
        {
            return;
        }

        var resources = global::Avalonia.Application.Current?.Resources
            ?? throw new InvalidOperationException("Application resources are not available.");
        var parsed = Color.Parse(normalized);
        if (!SetBrushColor(resources, key, parsed))
        {
            return;
        }

        // A ColorView can emit dozens of changes per second. During preview we update
        // only the requested MERD brush; rebuilding all Fluent aliases here would
        // invalidate most of the visual tree and can create an unbounded render queue.
        CurrentTheme = MerdUiTheme.Custom;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public UiThemeSnapshot CaptureSnapshot()
        => new(CurrentTheme, GetCurrentColors(), GetCurrentFontFamily(), GetCurrentCornerRadius());

    public void Restore(UiThemeSnapshot snapshot, bool persist = false)
    {
        ApplyPalette(snapshot.Colors, snapshot.FontFamily, snapshot.CornerRadius);
        CurrentTheme = snapshot.Theme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);

        if (persist)
        {
            if (snapshot.Theme == MerdUiTheme.Custom)
            {
                Persist(new UiSettings
                {
                    Theme = MerdUiTheme.Custom.ToString(),
                    Colors = snapshot.Colors.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                    FontFamily = snapshot.FontFamily,
                    CornerRadius = snapshot.CornerRadius
                });
            }
            else
            {
                Apply(snapshot.Theme, persist: true);
            }
        }
    }

    public IReadOnlyDictionary<string, string> GetPresetColors(MerdUiTheme theme)
    {
        var palette = theme switch
        {
            MerdUiTheme.Modern => ModernPalette,
            MerdUiTheme.Alternative => AlternativePalette,
            _ => throw new ArgumentException("Custom does not have a fixed preset.", nameof(theme))
        };

        return palette.Brushes.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, string> GetCurrentColors()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in Definitions)
        {
            result[definition.Key] = GetColor(definition.Key, AlternativePalette.Brushes[definition.Key]);
        }

        return result;
    }

    public IReadOnlyDictionary<string, string> CreateEditorPalette()
    {
        var colors = GetCurrentColors();
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["workspace"] = colors["MerdWorkspaceBrush"],
            ["page"] = colors["MerdPageBrush"],
            ["ink"] = colors["MerdTextBrush"],
            ["muted"] = colors["MerdMutedTextBrush"],
            ["subtle"] = colors["MerdSubtleSurfaceBrush"],
            ["surface"] = colors["MerdSurfaceBrush"],
            ["input"] = colors["MerdToolbarInputBrush"],
            ["border"] = colors["MerdBorderBrush"],
            ["strongBorder"] = colors["MerdStrongBorderBrush"],
            ["selection"] = colors["MerdHighlightBrush"],
            ["selectionText"] = colors["MerdHighlightTextBrush"],
            ["accent"] = colors["MerdAccentBrush"],
            ["accentSubtle"] = colors["MerdAccentSubtleBrush"],
            ["danger"] = colors["MerdErrorBrush"],
            ["dangerSubtle"] = colors["MerdErrorSubtleBrush"],
            ["link"] = colors["MerdAccentBrush"],
            ["placeholder"] = colors["MerdMutedTextBrush"],
            ["shadow"] = colors["MerdShadowBrush"]
        };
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

    public static string ToHex(Color color)
        => FormattableString.Invariant($"#{color.R:X2}{color.G:X2}{color.B:X2}");

    public static bool TryNormalizeColor(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            normalized = ToHex(Color.Parse(value.Trim()));
            return true;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            return false;
        }
    }

    private void ApplyPalette(IReadOnlyDictionary<string, string> colors, string fontFamily, double cornerRadius)
    {
        var resources = global::Avalonia.Application.Current?.Resources
            ?? throw new InvalidOperationException("Application resources are not available.");

        foreach (var definition in Definitions)
        {
            var fallback = AlternativePalette.Brushes[definition.Key];
            var value = colors.TryGetValue(definition.Key, out var candidate) && TryNormalizeColor(candidate, out var normalized)
                ? normalized
                : fallback;
            SetBrushColor(resources, definition.Key, Color.Parse(value));
        }

        resources["MerdUiFontFamily"] = new FontFamily(fontFamily);
        resources["MerdControlCornerRadius"] = new CornerRadius(Math.Clamp(cornerRadius, 0, 16));
        ApplyFluentResourceAliases(resources);
    }


    private static bool SetBrushColor(IResourceDictionary resources, string key, Color color)
    {
        if (resources.TryGetResource(key, null, out var resource) && resource is SolidColorBrush brush)
        {
            if (brush.Color == color)
            {
                return false;
            }

            brush.Color = color;
            return true;
        }

        resources[key] = new SolidColorBrush(color);
        return true;
    }

    private static void ApplyFluentResourceAliases(IResourceDictionary resources)
    {
        var highlight = GetResourceColor(resources, "MerdHighlightBrush", "#316AC5");
        var accentSubtle = GetResourceBrush(resources, "MerdAccentSubtleBrush", "#D6E5FA");
        var surface = GetResourceBrush(resources, "MerdSurfaceBrush", "#F2F2F2");
        var subtle = GetResourceBrush(resources, "MerdSubtleSurfaceBrush", "#E4E6E8");
        var input = GetResourceBrush(resources, "MerdToolbarInputBrush", "#FFFFFF");
        var border = GetResourceBrush(resources, "MerdBorderBrush", "#20242A");
        var strongBorder = GetResourceBrush(resources, "MerdStrongBorderBrush", "#69717A");
        var text = GetResourceBrush(resources, "MerdTextBrush", "#171717");
        var muted = GetResourceBrush(resources, "MerdMutedTextBrush", "#4A4A4A");
        var chromeText = GetResourceBrush(resources, "MerdChromeTextBrush", "#FFFFFF");

        foreach (var key in new[]
                 {
                     "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2",
                     "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2",
                     "SystemAccentColorDark3"
                 })
        {
            resources[key] = highlight;
        }

        SetAliases(resources, new[]
        {
            "SystemControlHighlightAccentBrush",
            "SystemControlForegroundAccentBrush",
            "SystemControlBackgroundAccentBrush",
            "SystemControlHighlightListAccentMediumBrush",
            "SystemControlHighlightListAccentHighBrush",
            "SystemControlHighlightBaseHighBrush"
        }, new SolidColorBrush(highlight));

        SetAliases(resources, new[]
        {
            "SystemControlHighlightListAccentLowBrush",
            "SystemControlHighlightBaseMediumBrush"
        }, accentSubtle);

        SetAliases(resources, new[]
        {
            "SystemControlBackgroundAltHighBrush",
            "SystemControlBackgroundAltMediumHighBrush",
            "SystemControlBackgroundBaseHighBrush",
            "SystemControlBackgroundBaseMediumHighBrush",
            "SystemControlBackgroundChromeWhiteBrush"
        }, surface);

        SetAliases(resources, new[]
        {
            "SystemControlBackgroundAltMediumBrush",
            "SystemControlBackgroundAltMediumLowBrush",
            "SystemControlBackgroundAltLowBrush",
            "SystemControlBackgroundBaseLowBrush",
            "SystemControlBackgroundBaseMediumLowBrush",
            "SystemControlBackgroundBaseMediumBrush",
            "SystemControlBackgroundChromeMediumLowBrush",
            "SystemControlHighlightBaseLowBrush",
            "SystemControlHighlightBaseMediumLowBrush",
            "SystemControlDisabledBaseLowBrush"
        }, subtle);

        SetAliases(resources, new[]
        {
            "TextControlBackground",
            "TextControlBackgroundFocused",
            "TextControlBackgroundPointerOver"
        }, input);

        SetAliases(resources, new[]
        {
            "SystemControlBorderBaseLowBrush",
            "SystemControlBorderBaseMediumLowBrush",
            "SystemControlBorderChromeBlackLowBrush",
            "SystemControlBorderChromeBlackMediumLowBrush"
        }, border);

        SetAliases(resources, new[]
        {
            "SystemControlBorderBaseMediumBrush",
            "SystemControlBorderBaseMediumHighBrush",
            "SystemControlBorderBaseHighBrush",
            "SystemControlBorderChromeBlackMediumBrush",
            "SystemControlBorderChromeBlackHighBrush"
        }, strongBorder);

        SetAliases(resources, new[]
        {
            "SystemControlForegroundBaseHighBrush",
            "SystemControlForegroundChromeBlackHighBrush"
        }, text);

        SetAliases(resources, new[]
        {
            "SystemControlForegroundBaseMediumHighBrush",
            "SystemControlForegroundBaseMediumBrush",
            "SystemControlForegroundBaseMediumLowBrush",
            "SystemControlForegroundBaseLowBrush",
            "SystemControlDisabledBaseMediumLowBrush",
            "SystemControlDisabledBaseMediumBrush",
            "SystemControlDisabledChromeDisabledLowBrush"
        }, muted);

        SetAliases(resources, new[]
        {
            "SystemControlForegroundAltHighBrush",
            "SystemControlForegroundChromeWhiteBrush"
        }, chromeText);

    }

    private static void SetAliases(IResourceDictionary resources, IEnumerable<string> keys, IBrush brush)
    {
        foreach (var key in keys)
        {
            resources[key] = brush;
        }
    }

    private static Color GetResourceColor(IResourceDictionary resources, string key, string fallback)
        => resources.TryGetResource(key, null, out var resource) && resource is ISolidColorBrush brush
            ? brush.Color
            : Color.Parse(fallback);

    private static IBrush GetResourceBrush(IResourceDictionary resources, string key, string fallback)
        => resources.TryGetResource(key, null, out var resource) && resource is IBrush brush
            ? brush
            : new SolidColorBrush(Color.Parse(fallback));

    private string GetColor(string key, string fallback)
    {
        var resources = global::Avalonia.Application.Current?.Resources;
        if (resources is not null &&
            resources.TryGetResource(key, null, out var resource) &&
            resource is ISolidColorBrush brush)
        {
            return ToHex(brush.Color);
        }

        return fallback;
    }

    private string GetCurrentFontFamily()
    {
        var resources = global::Avalonia.Application.Current?.Resources;
        if (resources is not null &&
            resources.TryGetResource("MerdUiFontFamily", null, out var resource) &&
            resource is FontFamily fontFamily)
        {
            return fontFamily.ToString();
        }

        return AlternativePalette.FontFamily;
    }

    private double GetCurrentCornerRadius()
    {
        var resources = global::Avalonia.Application.Current?.Resources;
        if (resources is not null &&
            resources.TryGetResource("MerdControlCornerRadius", null, out var resource) &&
            resource is CornerRadius radius)
        {
            return radius.TopLeft;
        }

        return AlternativePalette.CornerRadius;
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

    private void Persist(UiSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions
            {
                WriteIndented = true
            }));
        }
        catch
        {
            // Theme persistence is a convenience; applying the theme must still succeed.
        }
    }

    private sealed class UiSettings
    {
        public string? Theme { get; init; }
        public Dictionary<string, string>? Colors { get; init; }
        public string? FontFamily { get; init; }
        public double? CornerRadius { get; init; }
    }

    private sealed record ThemePalette(
        string FontFamily,
        double CornerRadius,
        IReadOnlyDictionary<string, string> Brushes);

    private static readonly UiColorDefinition[] Definitions =
    [
        new("MerdWindowBackgroundBrush", "Application background", "General"),
        new("MerdMenuBrush", "Top menu bar", "Menus"),
        new("MerdMenuPopupBrush", "Menu popups", "Menus"),
        new("MerdToolbarBrush", "Formatting toolbar", "Toolbar"),
        new("MerdToolbarButtonBrush", "Background behind icons", "Toolbar"),
        new("MerdToolbarInputBrush", "Toolbar fields", "Toolbar"),
        new("MerdStatusBarBrush", "Bottom status bar", "Status bar"),
        new("MerdSurfaceBrush", "Primary surfaces", "General"),
        new("MerdSubtleSurfaceBrush", "Secondary surfaces", "General"),
        new("MerdWorkspaceBrush", "Background around the sheet", "Editor"),
        new("MerdPageBrush", "A4 sheet", "Editor"),
        new("MerdPanelBrush", "Chapters and pages panel", "Navigator"),
        new("MerdPanelTextBrush", "Navigator text", "Navigator"),
        new("MerdPanelMutedTextBrush", "Muted navigator text", "Navigator"),
        new("MerdTreeGuideBrush", "Tree connector lines", "Navigator"),
        new("MerdBorderBrush", "Regular borders", "Borders"),
        new("MerdStrongBorderBrush", "Strong borders and dividers", "Borders"),
        new("MerdTextBrush", "Primary text", "Text"),
        new("MerdMutedTextBrush", "Secondary text", "Text"),
        new("MerdChromeTextBrush", "Text on dark bars", "Text"),
        new("MerdHighlightBrush", "Hover and selection", "Interaction"),
        new("MerdHighlightTextBrush", "Text on selection", "Interaction"),
        new("MerdAccentBrush", "Accent and progress", "Interaction"),
        new("MerdAccentSubtleBrush", "Subtle accent background", "Interaction"),
        new("MerdDialogBackgroundBrush", "Dialog background", "Dialogs"),
        new("MerdDialogTextBrush", "Dialog text", "Dialogs"),
        new("MerdDialogInputBrush", "Dialog input fields", "Dialogs"),
        new("MerdErrorBrush", "Errors", "Feedback"),
        new("MerdErrorSubtleBrush", "Error background", "Feedback"),
        new("MerdBusyOverlayBrush", "Busy overlay", "Feedback"),
        new("MerdShadowBrush", "Sheet shadow", "Editor"),
        new("MerdDefaultHighlightBrush", "Default text highlighter", "Editor")
    ];

    private static readonly ThemePalette AlternativePalette = new(
        "Tahoma, Segoe UI, Arial",
        2,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MerdWindowBackgroundBrush"] = "#C9CCD1",
            ["MerdMenuBrush"] = "#2F3338",
            ["MerdMenuPopupBrush"] = "#2F3338",
            ["MerdToolbarBrush"] = "#2F3338",
            ["MerdToolbarButtonBrush"] = "#3A3F45",
            ["MerdToolbarInputBrush"] = "#FFFFFF",
            ["MerdStatusBarBrush"] = "#4B4F56",
            ["MerdSurfaceBrush"] = "#F2F2F2",
            ["MerdSubtleSurfaceBrush"] = "#E4E6E8",
            ["MerdWorkspaceBrush"] = "#C9CCD1",
            ["MerdPageBrush"] = "#FFFFFF",
            ["MerdBorderBrush"] = "#20242A",
            ["MerdStrongBorderBrush"] = "#69717A",
            ["MerdTextBrush"] = "#171717",
            ["MerdMutedTextBrush"] = "#4A4A4A",
            ["MerdChromeTextBrush"] = "#FFFFFF",
            ["MerdHighlightBrush"] = "#316AC5",
            ["MerdHighlightTextBrush"] = "#FFFFFF",
            ["MerdAccentBrush"] = "#316AC5",
            ["MerdAccentSubtleBrush"] = "#D6E5FA",
            ["MerdPanelBrush"] = "#4B4F56",
            ["MerdPanelTextBrush"] = "#FFFFFF",
            ["MerdPanelMutedTextBrush"] = "#DDE1E6",
            ["MerdTreeGuideBrush"] = "#AAB0B8",
            ["MerdDialogBackgroundBrush"] = "#D9DBDE",
            ["MerdDialogTextBrush"] = "#171717",
            ["MerdDialogInputBrush"] = "#FFFFFF",
            ["MerdErrorBrush"] = "#B42318",
            ["MerdErrorSubtleBrush"] = "#FDECEC",
            ["MerdBusyOverlayBrush"] = "#000000",
            ["MerdShadowBrush"] = "#000000",
            ["MerdDefaultHighlightBrush"] = "#FFF59D"
        });

    private static readonly ThemePalette ModernPalette = new(
        "Inter, Segoe UI, Arial",
        4,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MerdWindowBackgroundBrush"] = "#F3F3F3",
            ["MerdMenuBrush"] = "#FFFFFF",
            ["MerdMenuPopupBrush"] = "#FFFFFF",
            ["MerdToolbarBrush"] = "#FAFAFA",
            ["MerdToolbarButtonBrush"] = "#F3F3F3",
            ["MerdToolbarInputBrush"] = "#FFFFFF",
            ["MerdStatusBarBrush"] = "#FFFFFF",
            ["MerdSurfaceBrush"] = "#FFFFFF",
            ["MerdSubtleSurfaceBrush"] = "#F8F8F8",
            ["MerdWorkspaceBrush"] = "#E1E1E1",
            ["MerdPageBrush"] = "#FFFFFF",
            ["MerdBorderBrush"] = "#D1D1D1",
            ["MerdStrongBorderBrush"] = "#B9B9B9",
            ["MerdTextBrush"] = "#202020",
            ["MerdMutedTextBrush"] = "#666666",
            ["MerdChromeTextBrush"] = "#202020",
            ["MerdHighlightBrush"] = "#315F8F",
            ["MerdHighlightTextBrush"] = "#FFFFFF",
            ["MerdAccentBrush"] = "#315F8F",
            ["MerdAccentSubtleBrush"] = "#E8F1FA",
            ["MerdPanelBrush"] = "#FFFFFF",
            ["MerdPanelTextBrush"] = "#202020",
            ["MerdPanelMutedTextBrush"] = "#666666",
            ["MerdTreeGuideBrush"] = "#BFC5CC",
            ["MerdDialogBackgroundBrush"] = "#F3F3F3",
            ["MerdDialogTextBrush"] = "#202020",
            ["MerdDialogInputBrush"] = "#FFFFFF",
            ["MerdErrorBrush"] = "#A4262C",
            ["MerdErrorSubtleBrush"] = "#FDEBEC",
            ["MerdBusyOverlayBrush"] = "#000000",
            ["MerdShadowBrush"] = "#000000",
            ["MerdDefaultHighlightBrush"] = "#FFF59D"
        });
}
