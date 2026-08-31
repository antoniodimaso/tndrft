using System.Text.Json;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Services;

public enum UiTheme
{
    Modern,
    Customized
}

public sealed record UiColorDefinition(string Key, string Label, string Group);

public sealed record UiThemeSnapshot(
    UiTheme Theme,
    IReadOnlyDictionary<string, string> Colors,
    string FontFamily,
    double CornerRadius);

public sealed class ThemeContractException(string message) : InvalidOperationException(message);

public sealed class ThemeValidationException(string message) : ArgumentException(message);

public sealed class ThemeStorageException(string message, Exception innerException) : IOException(message, innerException);

public sealed class UiThemeService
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
    private readonly IResourceDictionary _resources;

    private ThemePalette? _customizedPalette;

    public UiThemeService()
        : this(GetApplicationResources())
    {
    }

    internal UiThemeService(IResourceDictionary resources)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
    }

    public event EventHandler? ThemeChanged;

    public UiTheme CurrentTheme { get; private set; } = UiTheme.Modern;

    public bool HasCustomizedPalette => _customizedPalette is not null;

    public static IReadOnlyList<UiColorDefinition> ColorDefinitions => Definitions;

    public async Task ApplyStoredThemeAsync(CancellationToken cancellationToken = default)
    {
        long settingsLength;
        try
        {
            settingsLength = await Task.Run(
                    () => new FileInfo(_settingsPath).Length,
                    cancellationToken)
                .ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            ApplyPreview(UiTheme.Modern, ModernPalette);
            return;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            throw new ThemeStorageException($"Could not inspect UI settings at '{_settingsPath}'.", exception);
        }

        UiSettings settings;
        try
        {
            if (settingsLength > 1024L * 1024L)
            {
                throw new ThemeStorageException("UI settings exceed the one-megabyte limit.", new InvalidDataException());
            }

            var json = await File.ReadAllTextAsync(_settingsPath, cancellationToken).ConfigureAwait(true);
            settings = JsonSerializer.Deserialize<UiSettings>(json, SettingsJson)
                ?? throw new ThemeValidationException("UI settings must contain a JSON object.");
        }
        catch (ThemeStorageException)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception) || exception is JsonException)
        {
            throw new ThemeStorageException($"Could not load UI settings from '{_settingsPath}'.", exception);
        }

        var customizedPalette = ReadCustomizedPalette(settings);
        var requestedTheme = ParseStoredTheme(settings.Theme);
        var palette = requestedTheme switch
        {
            UiTheme.Modern => ModernPalette,
            UiTheme.Customized when customizedPalette is not null => customizedPalette,
            UiTheme.Customized => throw new ThemeValidationException(
                "The stored Customized theme does not contain a customized palette."),
            _ => throw new ThemeValidationException($"Stored theme value '{settings.Theme}' is invalid.")
        };

        ApplyPalette(palette.Brushes, palette.FontFamily, palette.CornerRadius);
        _customizedPalette = customizedPalette;
        CurrentTheme = requestedTheme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);

        if (!string.Equals(settings.Theme, requestedTheme.ToString(), StringComparison.Ordinal))
        {
            await PersistStateAsync(cancellationToken).ConfigureAwait(true);
        }
    }

    public async Task ApplyAsync(UiTheme theme, bool persist = true, CancellationToken cancellationToken = default)
    {
        var palette = theme switch
        {
            UiTheme.Modern => ModernPalette,
            UiTheme.Customized when _customizedPalette is not null => _customizedPalette!,
            UiTheme.Customized => throw new InvalidOperationException(
                "No Customized palette has been saved yet."),
            _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, null)
        };

        if (persist)
        {
            await PersistStateAsync(theme, _customizedPalette, cancellationToken).ConfigureAwait(true);
        }

        ApplyPreview(theme, palette);
    }

    public async Task SaveCustomizedAsync(
        IReadOnlyDictionary<string, string> colors,
        bool persist = true,
        string? fontFamily = null,
        double? cornerRadius = null,
        CancellationToken cancellationToken = default)
    {
        var merged = MergeColors(colors, ModernPalette.Brushes, rejectUnknownKeys: true);
        var effectiveFont = string.IsNullOrWhiteSpace(fontFamily)
            ? _customizedPalette?.FontFamily ?? ModernPalette.FontFamily
            : fontFamily.Trim();
        var effectiveCorner = cornerRadius
            ?? _customizedPalette?.CornerRadius
            ?? ModernPalette.CornerRadius;

        ValidateTypography(effectiveFont, effectiveCorner);
        var palette = new ThemePalette(effectiveFont, effectiveCorner, merged);

        if (persist)
        {
            await PersistStateAsync(UiTheme.Customized, palette, cancellationToken).ConfigureAwait(true);
        }

        ApplyPalette(merged, effectiveFont, effectiveCorner);
        _customizedPalette = palette;
        CurrentTheme = UiTheme.Customized;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PreviewCustomized(IReadOnlyDictionary<string, string> colors)
    {
        var merged = MergeColors(colors, ModernPalette.Brushes, rejectUnknownKeys: true);
        var fontFamily = _customizedPalette?.FontFamily ?? ModernPalette.FontFamily;
        var cornerRadius = _customizedPalette?.CornerRadius ?? ModernPalette.CornerRadius;
        ApplyPalette(merged, fontFamily, cornerRadius);
        CurrentTheme = UiTheme.Customized;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PreviewCustomizedColor(string key, string color)
    {
        if (!Definitions.Any(definition => string.Equals(definition.Key, key, StringComparison.Ordinal)))
        {
            throw new ThemeValidationException($"'{key}' is not a supported semantic color resource.");
        }

        if (!TryNormalizeColor(color, out var normalized))
        {
            throw new ThemeValidationException($"'{color}' is not a valid color for '{key}'.");
        }

        var parsed = Color.Parse(normalized);
        SetBrushColor(_resources, key, parsed);

        if (string.Equals(key, "SelectionBrush", StringComparison.Ordinal))
        {
            SetSystemAccentColors(_resources, parsed);
        }

        CurrentTheme = UiTheme.Customized;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public UiThemeSnapshot CaptureSnapshot()
        => new(
            CurrentTheme,
            GetCurrentColors(_resources),
            GetCurrentFontFamily(_resources),
            GetCurrentCornerRadius(_resources));

    public void Restore(UiThemeSnapshot snapshot)
    {
        var restoredPalette = snapshot.Theme == UiTheme.Customized
            ? new ThemePalette(
                snapshot.FontFamily,
                snapshot.CornerRadius,
                MergeColors(snapshot.Colors, ModernPalette.Brushes, rejectUnknownKeys: true))
            : _customizedPalette;

        ApplyPalette(snapshot.Colors, snapshot.FontFamily, snapshot.CornerRadius);
        CurrentTheme = snapshot.Theme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
        if (snapshot.Theme == UiTheme.Customized)
        {
            _customizedPalette = restoredPalette;
        }
    }

    public static IReadOnlyDictionary<string, string> GetModernColors()
        => ModernPalette.Brushes.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> GetCustomizedColors()
        => (_customizedPalette?.Brushes ?? ModernPalette.Brushes)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    public static IReadOnlyDictionary<string, string> GetCurrentColors()
        => GetCurrentColors(GetApplicationResources());

    private static Dictionary<string, string> GetCurrentColors(IResourceDictionary resources)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in Definitions)
        {
            result[definition.Key] = GetColor(resources, definition.Key);
        }

        return result;
    }

    public static IReadOnlyDictionary<string, string> CreateEditorPalette()
    {
        var colors = GetCurrentColors();
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["workspace"] = colors["WorkspaceBrush"],
            ["page"] = colors["PageBrush"],
            ["ink"] = colors["TextBrush"],
            ["muted"] = colors["MutedTextBrush"],
            ["subtle"] = colors["SurfaceBrush"],
            ["surface"] = colors["SurfaceBrush"],
            ["input"] = colors["InputBrush"],
            ["border"] = colors["BorderBrush"],
            ["strongBorder"] = colors["BorderBrush"],
            ["selection"] = colors["SelectionBrush"],
            ["selectionText"] = colors["SelectionTextBrush"],
            ["accent"] = colors["SelectionBrush"],
            ["accentSubtle"] = colors["SelectionBrush"],
            ["danger"] = colors["ErrorBrush"],
            ["dangerSubtle"] = colors["SurfaceBrush"],
            ["link"] = colors["SelectionBrush"],
            ["placeholder"] = colors["MutedTextBrush"],
            ["shadow"] = colors["ShadowBrush"]
        };
    }

    public static IBrush GetBrush(string key)
        => GetResource<IBrush>(key);

    public static T GetResource<T>(string key)
    {
        var resources = GetApplicationResources();
        return resources.TryGetResource(key, null, out var resource) && resource is T typed
            ? typed
            : throw new ThemeContractException(
                $"Required theme resource '{key}' is missing or is not a {typeof(T).Name}.");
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
        ValidateTypography(fontFamily, cornerRadius);
        var plannedColors = MergeColors(colors, ModernPalette.Brushes, rejectUnknownKeys: false);
        var requiredBrushes = Definitions.ToDictionary(
            definition => definition.Key,
            definition => GetRequiredSolidBrush(_resources, definition.Key),
            StringComparer.Ordinal);
        _ = GetRequiredResource<FontFamily>(_resources, "UiFontFamily");
        _ = GetRequiredResource<CornerRadius>(_resources, "ControlCornerRadius");

        var brushes = requiredBrushes.ToDictionary(
            pair => pair.Key,
            pair => pair.Value as SolidColorBrush ?? new SolidColorBrush(pair.Value.Color),
            StringComparer.Ordinal);

        foreach (var pair in brushes)
        {
            if (!ReferenceEquals(pair.Value, requiredBrushes[pair.Key]))
            {
                _resources[pair.Key] = pair.Value;
            }
        }

        foreach (var definition in Definitions)
        {
            brushes[definition.Key].Color = Color.Parse(plannedColors[definition.Key]);
        }

        _resources["UiFontFamily"] = new FontFamily(fontFamily);
        _resources["ControlCornerRadius"] = new CornerRadius(cornerRadius);
        ApplyFluentResourceAliases(_resources);
    }

    private static Dictionary<string, string> MergeColors(
        IReadOnlyDictionary<string, string> colors,
        IReadOnlyDictionary<string, string> fallbackColors,
        bool rejectUnknownKeys)
    {
        ArgumentNullException.ThrowIfNull(colors);
        if (rejectUnknownKeys)
        {
            var knownKeys = Definitions.Select(definition => definition.Key).ToHashSet(StringComparer.Ordinal);
            var unknownKey = colors.Keys.FirstOrDefault(key => !knownKeys.Contains(key));
            if (unknownKey is not null)
            {
                throw new ThemeValidationException($"'{unknownKey}' is not a supported semantic color resource.");
            }
        }

        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in Definitions)
        {
            var fallback = fallbackColors[definition.Key];
            if (!colors.TryGetValue(definition.Key, out var candidate))
            {
                merged[definition.Key] = fallback;
                continue;
            }
            if (!TryNormalizeColor(candidate, out var normalized))
            {
                throw new ThemeValidationException(
                    $"'{candidate}' is not a valid color for '{definition.Key}'.");
            }
            merged[definition.Key] = normalized;
        }

        return merged;
    }

    private static void SetBrushColor(global::Avalonia.Controls.IResourceDictionary resources, string key, Color color)
    {
        GetMutableSolidBrush(resources, key).Color = color;
    }

    private static void ApplyFluentResourceAliases(global::Avalonia.Controls.IResourceDictionary resources)
    {
        var selection = GetRequiredSolidBrush(resources, "SelectionBrush");
        var selectionText = GetRequiredSolidBrush(resources, "SelectionTextBrush");
        var surface = GetRequiredSolidBrush(resources, "SurfaceBrush");
        var input = GetRequiredSolidBrush(resources, "InputBrush");
        var border = GetRequiredSolidBrush(resources, "BorderBrush");
        var text = GetRequiredSolidBrush(resources, "TextBrush");
        var muted = GetRequiredSolidBrush(resources, "MutedTextBrush");

        SetSystemAccentColors(resources, selection.Color);

        SetAliases(resources, SelectionAliases, selection);

        SetAliases(resources, SelectionTextAliases, selectionText);

        SetAliases(resources, SurfaceAliases, surface);

        SetAliases(resources, InputAliases, input);

        SetAliases(resources, BorderAliases, border);

        SetAliases(resources, TextAliases, text);

        SetAliases(resources, MutedAliases, muted);

        SetAliases(resources, DockWorkspaceAliases, GetRequiredSolidBrush(resources, "WorkspaceBrush"));
        SetAliases(resources, DockAccentAliases, selection);
        SetAliases(resources, DockSurfaceAliases, surface);
        SetAliases(resources, DockActiveSurfaceAliases, GetRequiredSolidBrush(resources, "ChromeControlBrush"));
        SetAliases(resources, DockBorderAliases, border);
        SetAliases(resources, DockTextAliases, text);
        SetAliases(resources, DockMutedAliases, muted);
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

    private static string GetColor(IResourceDictionary resources, string key)
        => ToHex(GetRequiredSolidBrush(resources, key).Color);

    private static string GetCurrentFontFamily(IResourceDictionary resources)
        => GetRequiredResource<FontFamily>(resources, "UiFontFamily").ToString();

    private static double GetCurrentCornerRadius(IResourceDictionary resources)
        => GetRequiredResource<CornerRadius>(resources, "ControlCornerRadius").TopLeft;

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
        ValidateTypography(fontFamily, cornerRadius);
        return new ThemePalette(
            fontFamily,
            cornerRadius,
            MergeColors(colors, ModernPalette.Brushes, rejectUnknownKeys: false));
    }

    private static Dictionary<string, string> MigrateLegacyColors(IReadOnlyDictionary<string, string> stored)
    {
        var migrated = stored.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        CopyLegacyColor(migrated, stored, "ChromeBrush", "ToolbarBrush", "MenuBrush");
        CopyLegacyColor(migrated, stored, "ChromeControlBrush", "ToolbarButtonBrush");
        CopyLegacyColor(migrated, stored, "InputBrush", "ToolbarInputBrush", "DialogInputBrush");
        CopyLegacyColor(migrated, stored, "SurfaceBrush", "SurfaceBrush", "DialogBackgroundBrush", "MenuPopupBrush");
        CopyLegacyColor(migrated, stored, "BorderBrush", "BorderBrush", "StrongBorderBrush", "TreeGuideBrush");
        CopyLegacyColor(migrated, stored, "SelectionBrush", "HighlightBrush", "AccentBrush");
        CopyLegacyColor(migrated, stored, "SelectionTextBrush", "HighlightTextBrush");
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

    private static UiTheme ParseStoredTheme(string? value)
    {
        if (string.Equals(value, nameof(UiTheme.Modern), StringComparison.OrdinalIgnoreCase))
        {
            return UiTheme.Modern;
        }
        if (string.Equals(value, "Customized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            return UiTheme.Customized;
        }
        throw new ThemeValidationException($"'{value}' is not a supported stored UI theme.");
    }

    private Task PersistStateAsync(CancellationToken cancellationToken)
        => PersistStateAsync(CurrentTheme, _customizedPalette, cancellationToken);

    private async Task PersistStateAsync(
        UiTheme theme,
        ThemePalette? customizedPalette,
        CancellationToken cancellationToken)
    {
        var settings = new UiSettings
        {
            Theme = theme.ToString(),
            CustomizedColors = customizedPalette?.Brushes.ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                StringComparer.Ordinal),
            CustomizedFontFamily = customizedPalette?.FontFamily,
            CustomizedCornerRadius = customizedPalette?.CornerRadius
        };

        var directory = Path.GetDirectoryName(_settingsPath)!;
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(_settingsPath)}.{Guid.NewGuid():N}.tmp");
        Exception? operationFailure = null;
        try
        {
            var json = JsonSerializer.Serialize(settings, SettingsJson);
            await Task.Run(() => Directory.CreateDirectory(directory), cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(temporaryPath, json, cancellationToken).ConfigureAwait(false);
            await Task.Run(() => File.Move(temporaryPath, _settingsPath, overwrite: true), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            operationFailure = exception;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            operationFailure = exception;
        }

        Exception? cleanupFailure = null;
        try
        {
            await Task.Run(() => File.Delete(temporaryPath), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            cleanupFailure = exception;
        }

        if (operationFailure is OperationCanceledException && cleanupFailure is null)
        {
            ExceptionDispatchInfo.Capture(operationFailure).Throw();
        }
        if (operationFailure is not null || cleanupFailure is not null)
        {
            var cause = operationFailure is not null && cleanupFailure is not null
                ? new AggregateException(operationFailure, cleanupFailure)
                : operationFailure ?? cleanupFailure!;
            throw new ThemeStorageException($"Could not atomically save UI settings to '{_settingsPath}'.", cause);
        }
    }

    private void ApplyPreview(UiTheme theme, ThemePalette palette)
    {
        ApplyPalette(palette.Brushes, palette.FontFamily, palette.CornerRadius);
        CurrentTheme = theme;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static ISolidColorBrush GetRequiredSolidBrush(
        global::Avalonia.Controls.IResourceDictionary resources,
        string key)
        => GetRequiredResource<ISolidColorBrush>(resources, key);

    private static SolidColorBrush GetMutableSolidBrush(
        global::Avalonia.Controls.IResourceDictionary resources,
        string key)
    {
        var brush = GetRequiredSolidBrush(resources, key);
        if (brush is SolidColorBrush mutable)
        {
            return mutable;
        }

        var replacement = new SolidColorBrush(brush.Color);
        resources[key] = replacement;
        return replacement;
    }

    private static T GetRequiredResource<T>(
        global::Avalonia.Controls.IResourceDictionary resources,
        string key)
        => resources.TryGetResource(key, null, out var resource) && resource is T typed
            ? typed
            : throw new ThemeContractException(
                $"Required theme resource '{key}' is missing or is not a {typeof(T).Name}.");

    private static IResourceDictionary GetApplicationResources()
        => global::Avalonia.Application.Current?.Resources
            ?? throw new ThemeContractException("Application resources are not available.");

    private static void ValidateTypography(string fontFamily, double cornerRadius)
    {
        if (string.IsNullOrWhiteSpace(fontFamily))
        {
            throw new ThemeValidationException("The UI font family cannot be empty.");
        }
        if (!double.IsFinite(cornerRadius) || cornerRadius is < 0 or > 16)
        {
            throw new ThemeValidationException("The UI corner radius must be between 0 and 16.");
        }
    }

    private sealed class UiSettings
    {
        public string? Theme { get; init; }
        public Dictionary<string, string>? CustomizedColors { get; init; }
        public string? CustomizedFontFamily { get; init; }
        public double? CustomizedCornerRadius { get; init; }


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
        new("WindowBackgroundBrush", "Application background", "General"),
        new("ChromeBrush", "Menu and formatting bars", "Bars"),
        new("ChromeControlBrush", "Toolbar controls and icon buttons", "Bars"),
        new("StatusBarBrush", "Bottom status bar", "Bars"),
        new("SurfaceBrush", "Menus, dialogs and surfaces", "Surfaces"),
        new("InputBrush", "Input fields", "Surfaces"),
        new("WorkspaceBrush", "Background around the sheet", "Editor"),
        new("PageBrush", "A4 sheet", "Editor"),
        new("PanelBrush", "Chapters and pages panel", "Navigator"),
        new("PanelTextBrush", "Navigator text", "Navigator"),
        new("BorderBrush", "All borders and dividers", "Structure"),
        new("TextBrush", "Primary text", "Text"),
        new("MutedTextBrush", "Secondary and disabled text", "Text"),
        new("ChromeTextBrush", "Text on bars and toolbar controls", "Text"),
        new("SelectionBrush", "Hover, selection and accent", "Interaction"),
        new("SelectionTextBrush", "Text on hover and selection", "Interaction"),
        new("ErrorBrush", "Errors and destructive actions", "Feedback"),
        new("BusyOverlayBrush", "Busy overlay", "Feedback"),
        new("ShadowBrush", "Sheet shadow", "Editor"),
        new("DefaultHighlightBrush", "Default text highlighter", "Editor")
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

    private static readonly string[] DockWorkspaceAliases =
    ["DockThemeBackgroundBrush", "DockSurfaceWorkbenchBrush"];

    private static readonly string[] DockAccentAliases =
    ["DockThemeAccentBrush", "DockTabActiveIndicatorBrush"];

    private static readonly string[] DockSurfaceAliases =
    ["DockSurfacePanelBrush", "DockSurfaceHeaderBrush", "DockTabBackgroundBrush"];

    private static readonly string[] DockActiveSurfaceAliases =
    ["DockSurfaceHeaderActiveBrush", "DockTabActiveBackgroundBrush"];

    private static readonly string[] DockBorderAliases =
    ["DockBorderSubtleBrush", "DockSeparatorBrush"];

    private static readonly string[] DockTextAliases =
    ["DockThemeForegroundBrush", "DockTabActiveForegroundBrush"];

    private static readonly string[] DockMutedAliases =
    ["DockToolChromeIconBrush", "DockTabForegroundBrush", "DockChromeButtonForegroundBrush"];

    private static readonly ThemePalette ModernPalette = new(
        "Inter, Segoe UI, Arial",
        4,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WindowBackgroundBrush"] = "#F3F3F3",
            ["ChromeBrush"] = "#FFFFFF",
            ["ChromeControlBrush"] = "#F3F3F3",
            ["StatusBarBrush"] = "#FFFFFF",
            ["SurfaceBrush"] = "#FFFFFF",
            ["InputBrush"] = "#FFFFFF",
            ["WorkspaceBrush"] = "#E1E1E1",
            ["PageBrush"] = "#FFFFFF",
            ["PanelBrush"] = "#FFFFFF",
            ["PanelTextBrush"] = "#202020",
            ["BorderBrush"] = "#D1D1D1",
            ["TextBrush"] = "#202020",
            ["MutedTextBrush"] = "#666666",
            ["ChromeTextBrush"] = "#202020",
            ["SelectionBrush"] = "#315F8F",
            ["SelectionTextBrush"] = "#FFFFFF",
            ["ErrorBrush"] = "#A4262C",
            ["BusyOverlayBrush"] = "#000000",
            ["ShadowBrush"] = "#000000",
            ["DefaultHighlightBrush"] = "#FFF59D"
        });
}
