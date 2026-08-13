using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Services;

public enum MerdUiTheme
{
    Modern,
    Customized
}

public sealed record UiColorDefinition(string Key, string Label, string Group);

public sealed record UiThemeSnapshot(
    MerdUiTheme Theme,
    IReadOnlyDictionary<string, string> Colors,
    string FontFamily,
    double CornerRadius);

public sealed class UiThemeService(IErrorHandler? errors = null)
{
    private static readonly JsonSerializerOptions SettingsJson = new()
    {
        WriteIndented = true,
        MaxDepth = 32
    };
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MERD",
        "ui-settings.json");

    private ThemePalette? _customizedPalette;

    public event EventHandler? ThemeChanged;

    public MerdUiTheme CurrentTheme { get; private set; } = MerdUiTheme.Modern;

    public bool HasCustomizedPalette => _customizedPalette is not null;

    public static IReadOnlyList<UiColorDefinition> ColorDefinitions => Definitions;

    public void ApplyStoredTheme()
    {
        UiSettings? loadedSettings = null;
        try
        {
            if (File.Exists(_settingsPath))
            {
                if (new FileInfo(_settingsPath).Length > 1024L * 1024L)
                {
                    throw new InvalidDataException("UI settings are too large.");
                }
                var settings = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(_settingsPath), SettingsJson);
                if (settings is not null)
                {
                    loadedSettings = settings;
                    _customizedPalette = ReadCustomizedPalette(settings);
                    var requestedTheme = ParseStoredTheme(settings.Theme);
                    if (requestedTheme == MerdUiTheme.Customized && _customizedPalette is not null)
                    {
                        ApplyPalette(_customizedPalette.Brushes, _customizedPalette.FontFamily, _customizedPalette.CornerRadius);
                        CurrentTheme = MerdUiTheme.Customized;
                        ThemeChanged?.Invoke(this, EventArgs.Empty);
                        if (!string.Equals(settings.Theme, nameof(MerdUiTheme.Customized), StringComparison.Ordinal))
                        {
                            PersistState();
                        }
                        return;
                    }
                }
            }
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, "load UI settings", notifyUser: false);
        }

        Apply(MerdUiTheme.Modern, persist: false);
        if (loadedSettings is not null &&
            !string.Equals(loadedSettings.Theme, nameof(MerdUiTheme.Modern), StringComparison.Ordinal))
        {
            PersistState();
        }
    }

    public void Apply(MerdUiTheme theme, bool persist = true)
    {
        var palette = theme switch
        {
            MerdUiTheme.Modern => ModernPalette,
            MerdUiTheme.Customized when _customizedPalette is not null => _customizedPalette!,
            MerdUiTheme.Customized => throw new InvalidOperationException(
                "No Customized palette has been saved yet."),
            _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, null)
        };

        ApplyPalette(palette.Brushes, palette.FontFamily, palette.CornerRadius);
        CurrentTheme = theme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);

        if (persist)
        {
            PersistState();
        }
    }

    public void SaveCustomized(
        IReadOnlyDictionary<string, string> colors,
        bool persist = true,
        string? fontFamily = null,
        double? cornerRadius = null)
    {
        var merged = MergeColors(colors, ModernPalette.Brushes);
        var effectiveFont = string.IsNullOrWhiteSpace(fontFamily)
            ? _customizedPalette?.FontFamily ?? ModernPalette.FontFamily
            : fontFamily.Trim();
        var effectiveCorner = cornerRadius
            ?? _customizedPalette?.CornerRadius
            ?? ModernPalette.CornerRadius;

        _customizedPalette = new ThemePalette(effectiveFont, effectiveCorner, merged);
        ApplyPalette(merged, effectiveFont, effectiveCorner);
        CurrentTheme = MerdUiTheme.Customized;
        ThemeChanged?.Invoke(this, EventArgs.Empty);

        if (persist)
        {
            PersistState();
        }
    }

    public void PreviewCustomized(IReadOnlyDictionary<string, string> colors)
    {
        var merged = MergeColors(colors, ModernPalette.Brushes);
        var fontFamily = _customizedPalette?.FontFamily ?? ModernPalette.FontFamily;
        var cornerRadius = _customizedPalette?.CornerRadius ?? ModernPalette.CornerRadius;
        ApplyPalette(merged, fontFamily, cornerRadius);
        CurrentTheme = MerdUiTheme.Customized;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PreviewCustomizedColor(string key, string color)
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

        // Fluent aliases share the same brush instances, so a debounced preview only
        // mutates one brush and still updates every control that uses that semantic color.
        if (string.Equals(key, "MerdSelectionBrush", StringComparison.Ordinal))
        {
            SetSystemAccentColors(resources, parsed);
        }

        CurrentTheme = MerdUiTheme.Customized;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public UiThemeSnapshot CaptureSnapshot()
        => new(CurrentTheme, GetCurrentColors(), GetCurrentFontFamily(), GetCurrentCornerRadius());

    public void Restore(UiThemeSnapshot snapshot, bool persist = false)
    {
        ApplyPalette(snapshot.Colors, snapshot.FontFamily, snapshot.CornerRadius);
        CurrentTheme = snapshot.Theme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);

        if (!persist)
        {
            return;
        }

        if (snapshot.Theme == MerdUiTheme.Customized)
        {
            _customizedPalette = new ThemePalette(
                snapshot.FontFamily,
                snapshot.CornerRadius,
                MergeColors(snapshot.Colors, ModernPalette.Brushes));
        }

        PersistState();
    }

    public static IReadOnlyDictionary<string, string> GetModernColors()
        => ModernPalette.Brushes.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> GetCustomizedColors()
        => (_customizedPalette?.Brushes ?? ModernPalette.Brushes)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    public static IReadOnlyDictionary<string, string> GetCurrentColors()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in Definitions)
        {
            result[definition.Key] = GetColor(definition.Key, ModernPalette.Brushes[definition.Key]);
        }

        return result;
    }

    public static IReadOnlyDictionary<string, string> CreateEditorPalette()
    {
        var colors = GetCurrentColors();
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["workspace"] = colors["MerdWorkspaceBrush"],
            ["page"] = colors["MerdPageBrush"],
            ["ink"] = colors["MerdTextBrush"],
            ["muted"] = colors["MerdMutedTextBrush"],
            ["subtle"] = colors["MerdSurfaceBrush"],
            ["surface"] = colors["MerdSurfaceBrush"],
            ["input"] = colors["MerdInputBrush"],
            ["border"] = colors["MerdBorderBrush"],
            ["strongBorder"] = colors["MerdBorderBrush"],
            ["selection"] = colors["MerdSelectionBrush"],
            ["selectionText"] = colors["MerdSelectionTextBrush"],
            ["accent"] = colors["MerdSelectionBrush"],
            ["accentSubtle"] = colors["MerdSelectionBrush"],
            ["danger"] = colors["MerdErrorBrush"],
            ["dangerSubtle"] = colors["MerdSurfaceBrush"],
            ["link"] = colors["MerdSelectionBrush"],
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

    private static void ApplyPalette(IReadOnlyDictionary<string, string> colors, string fontFamily, double cornerRadius)
    {
        var resources = global::Avalonia.Application.Current?.Resources
            ?? throw new InvalidOperationException("Application resources are not available.");

        foreach (var definition in Definitions)
        {
            var fallback = ModernPalette.Brushes[definition.Key];
            var value = colors.TryGetValue(definition.Key, out var candidate) &&
                        TryNormalizeColor(candidate, out var normalized)
                ? normalized
                : fallback;
            SetBrushColor(resources, definition.Key, Color.Parse(value));
        }

        resources["MerdUiFontFamily"] = new FontFamily(fontFamily);
        resources["MerdControlCornerRadius"] = new CornerRadius(Math.Clamp(cornerRadius, 0, 16));
        ApplyFluentResourceAliases(resources);
    }

    private static Dictionary<string, string> MergeColors(
        IReadOnlyDictionary<string, string> colors,
        IReadOnlyDictionary<string, string> fallbackColors)
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in Definitions)
        {
            var fallback = fallbackColors[definition.Key];
            merged[definition.Key] = colors.TryGetValue(definition.Key, out var candidate) &&
                                     TryNormalizeColor(candidate, out var normalized)
                ? normalized
                : fallback;
        }

        return merged;
    }

    private static bool SetBrushColor(global::Avalonia.Controls.IResourceDictionary resources, string key, Color color)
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

    private static void ApplyFluentResourceAliases(global::Avalonia.Controls.IResourceDictionary resources)
    {
        var selection = GetResourceBrush(resources, "MerdSelectionBrush", "#315F8F");
        var selectionText = GetResourceBrush(resources, "MerdSelectionTextBrush", "#FFFFFF");
        var surface = GetResourceBrush(resources, "MerdSurfaceBrush", "#FFFFFF");
        var input = GetResourceBrush(resources, "MerdInputBrush", "#FFFFFF");
        var border = GetResourceBrush(resources, "MerdBorderBrush", "#D1D1D1");
        var text = GetResourceBrush(resources, "MerdTextBrush", "#202020");
        var muted = GetResourceBrush(resources, "MerdMutedTextBrush", "#666666");

        if (selection is ISolidColorBrush solidSelection)
        {
            SetSystemAccentColors(resources, solidSelection.Color);
        }

        SetAliases(resources, SelectionAliases, selection);

        SetAliases(resources, SelectionTextAliases, selectionText);

        SetAliases(resources, SurfaceAliases, surface);

        SetAliases(resources, InputAliases, input);

        SetAliases(resources, BorderAliases, border);

        SetAliases(resources, TextAliases, text);

        SetAliases(resources, MutedAliases, muted);
    }

    private static void SetSystemAccentColors(global::Avalonia.Controls.IResourceDictionary resources, Color color)
    {
        foreach (var key in SystemAccentColors)
        {
            resources[key] = color;
        }
    }

    private static void SetAliases(global::Avalonia.Controls.IResourceDictionary resources, IEnumerable<string> keys, IBrush brush)
    {
        foreach (var key in keys)
        {
            resources[key] = brush;
        }
    }

    private static IBrush GetResourceBrush(global::Avalonia.Controls.IResourceDictionary resources, string key, string fallback)
        => resources.TryGetResource(key, null, out var resource) && resource is IBrush brush
            ? brush
            : new SolidColorBrush(Color.Parse(fallback));

    private static string GetColor(string key, string fallback)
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

    private static string GetCurrentFontFamily()
    {
        var resources = global::Avalonia.Application.Current?.Resources;
        if (resources is not null &&
            resources.TryGetResource("MerdUiFontFamily", null, out var resource) &&
            resource is FontFamily fontFamily)
        {
            return fontFamily.ToString();
        }

        return ModernPalette.FontFamily;
    }

    private static double GetCurrentCornerRadius()
    {
        var resources = global::Avalonia.Application.Current?.Resources;
        if (resources is not null &&
            resources.TryGetResource("MerdControlCornerRadius", null, out var resource) &&
            resource is CornerRadius radius)
        {
            return radius.TopLeft;
        }

        return ModernPalette.CornerRadius;
    }

    private static ThemePalette? ReadCustomizedPalette(UiSettings settings)
    {
        var isLegacyCustom = string.Equals(settings.Theme, "Custom", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(settings.Theme, "Customized", StringComparison.OrdinalIgnoreCase);
        var storedColors = settings.CustomizedColors ?? (isLegacyCustom ? settings.Colors : null);
        if (storedColors is not { Count: > 0 })
        {
            return null;
        }

        var colors = MigrateLegacyColors(storedColors);
        var fontFamily = settings.CustomizedFontFamily
            ?? (isLegacyCustom ? settings.FontFamily : null)
            ?? ModernPalette.FontFamily;
        var cornerRadius = settings.CustomizedCornerRadius
            ?? (isLegacyCustom ? settings.CornerRadius : null)
            ?? ModernPalette.CornerRadius;
        return new ThemePalette(fontFamily, cornerRadius, MergeColors(colors, ModernPalette.Brushes));
    }

    private static Dictionary<string, string> MigrateLegacyColors(IReadOnlyDictionary<string, string> stored)
    {
        var migrated = stored.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        CopyLegacyColor(migrated, stored, "MerdChromeBrush", "MerdToolbarBrush", "MerdMenuBrush");
        CopyLegacyColor(migrated, stored, "MerdChromeControlBrush", "MerdToolbarButtonBrush");
        CopyLegacyColor(migrated, stored, "MerdInputBrush", "MerdToolbarInputBrush", "MerdDialogInputBrush");
        CopyLegacyColor(migrated, stored, "MerdSurfaceBrush", "MerdSurfaceBrush", "MerdDialogBackgroundBrush", "MerdMenuPopupBrush");
        CopyLegacyColor(migrated, stored, "MerdBorderBrush", "MerdBorderBrush", "MerdStrongBorderBrush", "MerdTreeGuideBrush");
        CopyLegacyColor(migrated, stored, "MerdSelectionBrush", "MerdHighlightBrush", "MerdAccentBrush");
        CopyLegacyColor(migrated, stored, "MerdSelectionTextBrush", "MerdHighlightTextBrush");
        return migrated;
    }

    private static void CopyLegacyColor(
        Dictionary<string, string> target,
        IReadOnlyDictionary<string, string> source,
        string destination,
        params string[] candidates)
    {
        if (target.ContainsKey(destination))
        {
            return;
        }

        foreach (var candidate in candidates)
        {
            if (source.TryGetValue(candidate, out var value))
            {
                target[destination] = value;
                return;
            }
        }
    }

    private static MerdUiTheme ParseStoredTheme(string? value)
    {
        if (string.Equals(value, "Customized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            return MerdUiTheme.Customized;
        }

        // Any removed or unknown legacy theme falls back to the regular Modern appearance.
        return MerdUiTheme.Modern;
    }

    private void PersistState()
    {
        var settings = new UiSettings
        {
            Theme = CurrentTheme.ToString(),
            CustomizedColors = _customizedPalette?.Brushes.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal),
            CustomizedFontFamily = _customizedPalette?.FontFamily,
            CustomizedCornerRadius = _customizedPalette?.CornerRadius
        };

        var directory = Path.GetDirectoryName(_settingsPath)!;
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(_settingsPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, SettingsJson));
            File.Move(temporaryPath, _settingsPath, overwrite: true);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, "save UI settings", notifyUser: false);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                errors?.Report(exception, "clean temporary UI settings", notifyUser: false);
            }
        }
    }

    private sealed class UiSettings
    {
        public string? Theme { get; init; }
        public Dictionary<string, string>? CustomizedColors { get; init; }
        public string? CustomizedFontFamily { get; init; }
        public double? CustomizedCornerRadius { get; init; }

        // Legacy 0.2.8 fields, read only for migration.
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
        new("MerdChromeBrush", "Menu and formatting bars", "Bars"),
        new("MerdChromeControlBrush", "Toolbar controls and icon buttons", "Bars"),
        new("MerdStatusBarBrush", "Bottom status bar", "Bars"),
        new("MerdSurfaceBrush", "Menus, dialogs and surfaces", "Surfaces"),
        new("MerdInputBrush", "Input fields", "Surfaces"),
        new("MerdWorkspaceBrush", "Background around the sheet", "Editor"),
        new("MerdPageBrush", "A4 sheet", "Editor"),
        new("MerdPanelBrush", "Chapters and pages panel", "Navigator"),
        new("MerdPanelTextBrush", "Navigator text", "Navigator"),
        new("MerdBorderBrush", "All borders and dividers", "Structure"),
        new("MerdTextBrush", "Primary text", "Text"),
        new("MerdMutedTextBrush", "Secondary and disabled text", "Text"),
        new("MerdChromeTextBrush", "Text on bars and toolbar controls", "Text"),
        new("MerdSelectionBrush", "Hover, selection and accent", "Interaction"),
        new("MerdSelectionTextBrush", "Text on hover and selection", "Interaction"),
        new("MerdErrorBrush", "Errors and destructive actions", "Feedback"),
        new("MerdBusyOverlayBrush", "Busy overlay", "Feedback"),
        new("MerdShadowBrush", "Sheet shadow", "Editor"),
        new("MerdDefaultHighlightBrush", "Default text highlighter", "Editor")
    ];

    private static readonly string[] SystemAccentColors =
    [
        "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2",
        "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2",
        "SystemAccentColorDark3"
    ];

    private static readonly string[] SelectionAliases =
    [
        "SystemControlHighlightAccentBrush", "SystemControlForegroundAccentBrush",
        "SystemControlBackgroundAccentBrush", "SystemControlHighlightListAccentLowBrush",
        "SystemControlHighlightListAccentMediumBrush", "SystemControlHighlightListAccentHighBrush",
        "SystemControlHighlightBaseLowBrush", "SystemControlHighlightBaseMediumLowBrush",
        "SystemControlHighlightBaseMediumBrush", "SystemControlHighlightBaseHighBrush"
    ];

    private static readonly string[] SelectionTextAliases =
    ["SystemControlForegroundAltHighBrush", "SystemControlForegroundChromeWhiteBrush"];

    private static readonly string[] SurfaceAliases =
    [
        "SystemControlBackgroundAltHighBrush", "SystemControlBackgroundAltMediumHighBrush",
        "SystemControlBackgroundAltMediumBrush", "SystemControlBackgroundAltMediumLowBrush",
        "SystemControlBackgroundAltLowBrush", "SystemControlBackgroundBaseHighBrush",
        "SystemControlBackgroundBaseMediumHighBrush", "SystemControlBackgroundBaseMediumBrush",
        "SystemControlBackgroundBaseMediumLowBrush", "SystemControlBackgroundBaseLowBrush",
        "SystemControlBackgroundChromeWhiteBrush", "SystemControlBackgroundChromeMediumLowBrush",
        "SystemControlDisabledBaseLowBrush"
    ];

    private static readonly string[] InputAliases =
    ["TextControlBackground", "TextControlBackgroundFocused", "TextControlBackgroundPointerOver"];

    private static readonly string[] BorderAliases =
    [
        "SystemControlBorderBaseLowBrush", "SystemControlBorderBaseMediumLowBrush",
        "SystemControlBorderBaseMediumBrush", "SystemControlBorderBaseMediumHighBrush",
        "SystemControlBorderBaseHighBrush", "SystemControlBorderChromeBlackLowBrush",
        "SystemControlBorderChromeBlackMediumLowBrush", "SystemControlBorderChromeBlackMediumBrush",
        "SystemControlBorderChromeBlackHighBrush"
    ];

    private static readonly string[] TextAliases =
    ["SystemControlForegroundBaseHighBrush", "SystemControlForegroundChromeBlackHighBrush"];

    private static readonly string[] MutedAliases =
    [
        "SystemControlForegroundBaseMediumHighBrush", "SystemControlForegroundBaseMediumBrush",
        "SystemControlForegroundBaseMediumLowBrush", "SystemControlForegroundBaseLowBrush",
        "SystemControlDisabledBaseMediumLowBrush", "SystemControlDisabledBaseMediumBrush",
        "SystemControlDisabledChromeDisabledLowBrush"
    ];

    private static readonly ThemePalette ModernPalette = new(
        "Inter, Segoe UI, Arial",
        4,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MerdWindowBackgroundBrush"] = "#F3F3F3",
            ["MerdChromeBrush"] = "#FFFFFF",
            ["MerdChromeControlBrush"] = "#F3F3F3",
            ["MerdStatusBarBrush"] = "#FFFFFF",
            ["MerdSurfaceBrush"] = "#FFFFFF",
            ["MerdInputBrush"] = "#FFFFFF",
            ["MerdWorkspaceBrush"] = "#E1E1E1",
            ["MerdPageBrush"] = "#FFFFFF",
            ["MerdPanelBrush"] = "#FFFFFF",
            ["MerdPanelTextBrush"] = "#202020",
            ["MerdBorderBrush"] = "#D1D1D1",
            ["MerdTextBrush"] = "#202020",
            ["MerdMutedTextBrush"] = "#666666",
            ["MerdChromeTextBrush"] = "#202020",
            ["MerdSelectionBrush"] = "#315F8F",
            ["MerdSelectionTextBrush"] = "#FFFFFF",
            ["MerdErrorBrush"] = "#A4262C",
            ["MerdBusyOverlayBrush"] = "#000000",
            ["MerdShadowBrush"] = "#000000",
            ["MerdDefaultHighlightBrush"] = "#FFF59D"
        });
}
