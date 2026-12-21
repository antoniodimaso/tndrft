using System.Text.Json;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Registry;
using tndrft.Extensibility.Loading;
using tndrft.Extensibility.Contracts;
using tndrft.Plugin.SDK;

namespace tndrft.Avalonia.Services;

internal enum LegacyTheme
{
    Modern,
    Blue,
    Customized
}

public sealed record UiColorDefinition(string Key, string Label, string Group);

public sealed class ThemeContractException(string message) : InvalidOperationException(message);

public sealed class ThemeValidationException(string message) : ArgumentException(message);

public sealed class ThemeStorageException(string message, Exception innerException) : IOException(message, innerException);

public sealed class UiThemeService
{
    private static readonly JsonSerializerOptions SettingsJson = new()
    {
        WriteIndented = true,
        MaxDepth = 32,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
    private readonly string _settingsPath;
    private readonly IResourceDictionary _resources;
    private readonly ThemeProfileStore _profiles;
    private string _activeThemeId = ThemeProfileStore.ClassicId;
    private string _fontFamily = "Segoe UI, Arial";
    private double _cornerRadius = 4;

    private PluginThemeCatalog? _pluginThemes;
    private Dictionary<string, Dictionary<string, Dictionary<string, string>>> _pluginOverrides = new(StringComparer.Ordinal);
    private Dictionary<string, string>? _previewCoreColors;

    public UiThemeService(IAppPaths paths)
        : this(GetApplicationResources(), paths.UiSettingsPath, paths.ThemesDirectory)
    {
    }

    internal UiThemeService(IResourceDictionary resources, string settingsPath)
        : this(resources, settingsPath, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "Themes"))
    {
    }

    private UiThemeService(IResourceDictionary resources, string settingsPath, string themesDirectory)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        _settingsPath = Path.GetFullPath(settingsPath);
        _profiles = new ThemeProfileStore(themesDirectory);
    }

    public event EventHandler? ThemeChanged;

    public string CurrentThemeId => _activeThemeId;
    public IReadOnlyList<ThemeProfileEntry> ThemeProfiles => _profiles.Entries;
    public ThemeProfileEntry RequireProfile(string id) => _profiles.Require(id);

    public static IReadOnlyList<UiColorDefinition> ColorDefinitions => Definitions;

    internal IReadOnlyList<PluginThemeTabDefinition> PluginThemeTabs => _pluginThemes?.Tabs ?? [];

    internal void ConfigurePluginAppearances(IReadOnlyPluginRegistry plugins, IPluginCatalog catalog)
    {
        _pluginThemes = new PluginThemeCatalog(plugins, catalog);
        ValidatePluginOverrides(_pluginOverrides);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ApplyStoredThemeAsync(CancellationToken cancellationToken = default)
    {
        await _profiles.LoadAsync(cancellationToken).ConfigureAwait(true);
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
            ApplyProfileInMemory(_profiles.Require(ThemeProfileStore.ClassicId).Profile);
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
            if (settings.SchemaVersion is < 1 or > 4)
                throw new ThemeValidationException($"UI settings schema version {settings.SchemaVersion} is unsupported.");
        }
        catch (ThemeStorageException)
        {
            throw;
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception) || exception is JsonException)
        {
            throw new ThemeStorageException($"Could not load UI settings from '{_settingsPath}'.", exception);
        }

        if (settings.SchemaVersion == 4)
        {
            _fontFamily = settings.UiFontFamily ?? ClassicPalette.FontFamily;
            _cornerRadius = settings.UiCornerRadius ?? ClassicPalette.CornerRadius;
            ValidateTypography(_fontFamily, _cornerRadius);
            ApplyProfileInMemory(_profiles.Require(settings.ActiveThemeId
                ?? throw new ThemeValidationException("UI settings omit the active theme ID.")).Profile);
            return;
        }

        var requiresAppearanceReset = settings.SchemaVersion < 3;
        var customizedPalette = requiresAppearanceReset ? null : ReadCustomizedPalette(settings);
        _pluginOverrides = requiresAppearanceReset
            ? new Dictionary<string, Dictionary<string, Dictionary<string, string>>>(StringComparer.Ordinal)
            : NormalizeStoredPluginColors(settings.PluginColors);
        var requestedTheme = requiresAppearanceReset ? LegacyTheme.Modern : ParseStoredTheme(settings.Theme);
        if (requestedTheme == LegacyTheme.Customized && customizedPalette is null)
            throw new ThemeValidationException("The stored Customized theme does not contain a customized palette.");

        _fontFamily = customizedPalette?.FontFamily ?? ClassicPalette.FontFamily;
        _cornerRadius = customizedPalette?.CornerRadius ?? ClassicPalette.CornerRadius;
        var migratedId = requestedTheme switch
        {
            LegacyTheme.Modern => ThemeProfileStore.ClassicId,
            LegacyTheme.Blue => ThemeProfileStore.BlueId,
            LegacyTheme.Customized => "custom",
            _ => throw new ThemeValidationException("Stored theme is invalid.")
        };
        if (customizedPalette is not null)
        {
            var migrated = ThemeProfileStore.Copy(
                _profiles.Require(ThemeProfileStore.ClassicId).Profile,
                "custom", "Custom", ThemeProfileStore.ClassicId) with
            {
                CoreColors = new Dictionary<string, string>(customizedPalette.Brushes, StringComparer.Ordinal),
                PluginColors = CloneMutablePluginColors(_pluginOverrides)
            };
            if (!_profiles.Contains("custom"))
                await _profiles.SaveAsync(migrated, cancellationToken).ConfigureAwait(true);
            else if (!string.Equals(
                JsonSerializer.Serialize(_profiles.Require("custom").Profile, SettingsJson),
                JsonSerializer.Serialize(migrated, SettingsJson), StringComparison.Ordinal))
                throw new ThemeValidationException("An interrupted theme migration conflicts with the existing Custom profile.");
        }
        await PersistActiveProfileAsync(migratedId, cancellationToken).ConfigureAwait(true);
        ApplyProfileInMemory(_profiles.Require(migratedId).Profile);
    }

    public async Task ApplyProfileAsync(string id, CancellationToken cancellationToken = default)
    {
        var profile = _profiles.Require(id).Profile;
        await PersistActiveProfileAsync(id, cancellationToken).ConfigureAwait(true);
        ApplyProfileInMemory(profile);
    }

    public async Task RecoverToClassicAsync(CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(_settingsPath, cancellationToken).ConfigureAwait(false);
        var settings = JsonSerializer.Deserialize<UiSettings>(json, SettingsJson)
            ?? throw new ThemeValidationException("UI settings must contain a JSON object.");
        if (settings.SchemaVersion != 4)
            throw new ThemeValidationException("Only current UI settings can recover an unavailable theme.");
        _fontFamily = settings.UiFontFamily ?? ClassicPalette.FontFamily;
        _cornerRadius = settings.UiCornerRadius ?? ClassicPalette.CornerRadius;
        ValidateTypography(_fontFamily, _cornerRadius);
        await PersistActiveProfileAsync(ThemeProfileStore.ClassicId, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveProfileAndApplyAsync(ThemeProfile profile, CancellationToken cancellationToken = default)
    {
        var previous = _profiles.Contains(profile.Id) ? _profiles.Require(profile.Id).Profile : null;
        await _profiles.SaveAsync(profile, cancellationToken).ConfigureAwait(true);
        try
        {
            await ApplyProfileAsync(profile.Id, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            try
            {
                if (previous is null) await _profiles.DeleteAsync(profile.Id, CancellationToken.None).ConfigureAwait(true);
                else await _profiles.SaveAsync(previous, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception rollbackException) when (ExceptionPolicy.IsOperational(rollbackException))
            {
                throw new ThemeStorageException("Saving the theme and rolling back both failed.",
                    new AggregateException(exception, rollbackException));
            }
            throw;
        }
    }

    public Task SaveProfileAsync(ThemeProfile profile, CancellationToken cancellationToken = default)
        => _profiles.SaveAsync(profile, cancellationToken);

    public ThemeProfile CreateProfile(string sourceId, string name)
        => _profiles.Duplicate(sourceId, name);

    public Task<ThemeImportResult> ImportProfileAsync(string path, CancellationToken cancellationToken = default)
        => _profiles.ImportAsync(path, cancellationToken);

    public Task ExportProfileAsync(string id, string path, CancellationToken cancellationToken = default)
        => _profiles.ExportAsync(id, path, cancellationToken);

    public async Task DeleteProfileAsync(string id, CancellationToken cancellationToken = default)
    {
        var entry = _profiles.Require(id);
        if (entry.IsBuiltIn) throw new ThemeValidationException($"Built-in theme '{id}' cannot be deleted.");
        var wasActive = _activeThemeId == id;
        if (wasActive)
            await ApplyProfileAsync(ThemeProfileStore.ClassicId, cancellationToken).ConfigureAwait(true);
        try
        {
            await _profiles.DeleteAsync(id, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            if (!wasActive) throw;
            try
            {
                await ApplyProfileAsync(id, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception rollbackException) when (ExceptionPolicy.IsOperational(rollbackException))
            {
                throw new ThemeStorageException("Deleting the active theme and rolling back both failed.",
                    new AggregateException(exception, rollbackException));
            }
            throw;
        }
    }

    internal void ApplyProfileInMemory(ThemeProfile profile)
    {
        ThemeProfileStore.Validate(profile);
        ApplyPalette(profile.CoreColors, _fontFamily, _cornerRadius);
        _pluginOverrides = CloneMutablePluginColors(profile.PluginColors);
        _previewCoreColors = null;
        _activeThemeId = profile.Id;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void PreviewProfileInMemory(ThemeProfile profile)
    {
        ThemeProfileStore.Validate(profile);
        ApplyPalette(profile.CoreColors, _fontFamily, _cornerRadius);
        _pluginOverrides = CloneMutablePluginColors(profile.PluginColors);
        _previewCoreColors = new Dictionary<string, string>(profile.CoreColors, StringComparer.Ordinal);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void RestoreActiveProfileInMemory()
        => ApplyProfileInMemory(_profiles.Require(_activeThemeId).Profile);

    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> GetResolvedPluginColors()
        => BuildResolvedPluginColors();

    private Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> BuildResolvedPluginColors()
    {
        if (_pluginThemes is null) return SnapshotPluginColors(_pluginOverrides);
        var presetColors = _previewCoreColors ?? _profiles.Require(_activeThemeId).Profile.CoreColors;
        var result = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>(StringComparer.Ordinal);
        foreach (var tab in _pluginThemes.Tabs)
        {
            var surfaces = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            foreach (var section in tab.Sections)
            {
                var colors = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var definition in section.Colors)
                {
                    colors[definition.Id] = TryGetPluginOverride(tab.PluginId, section.SurfaceId, definition.Id)
                        ?? ResolvePluginDefault(definition, presetColors);
                }
                surfaces[section.SurfaceId] = colors;
            }
            result[tab.PluginId] = surfaces;
        }
        return result;
    }

    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> GetPluginBaseColors(string baseId, string pluginId)
    {
        var baseProfile = _profiles.Require(baseId).Profile;
        var tab = _pluginThemes?.Tabs.FirstOrDefault(item =>
            string.Equals(item.PluginId, pluginId, StringComparison.Ordinal))
            ?? throw new ThemeValidationException($"Plug-in theme '{pluginId}' is not available.");
        return tab.Sections.ToDictionary(
            section => section.SurfaceId,
            section => (IReadOnlyDictionary<string, string>)section.Colors.ToDictionary(
                color => color.Id,
                color => baseProfile.PluginColors.TryGetValue(pluginId, out var surfaces)
                    && surfaces.TryGetValue(section.SurfaceId, out var slots)
                    && slots.TryGetValue(color.Id, out var stored)
                        ? stored
                        : ResolvePluginDefault(color, baseProfile.CoreColors),
                StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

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
            ["border"] = colors["ControlOutlineBrush"],
            ["strongBorder"] = colors["ControlOutlineBrush"],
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
        var plannedColors = MergeColors(colors, ClassicPalette.Brushes, rejectUnknownKeys: false);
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

    private static void ApplyFluentResourceAliases(global::Avalonia.Controls.IResourceDictionary resources)
    {
        var selection = GetRequiredSolidBrush(resources, "SelectionBrush");
        var panelTabAccent = GetRequiredSolidBrush(resources, "PanelTabAccentBrush");
        var selectionText = GetRequiredSolidBrush(resources, "SelectionTextBrush");
        var surface = GetRequiredSolidBrush(resources, "SurfaceBrush");
        var input = GetRequiredSolidBrush(resources, "InputBrush");
        var border = GetRequiredSolidBrush(resources, "ControlOutlineBrush");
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

        resources["ChromeBrush"] = GetRequiredSolidBrush(resources, "CommandBarBrush");
        resources["ChromeControlBrush"] = GetRequiredSolidBrush(resources, "CommandControlBrush");
        SetAliases(resources, DockWorkspaceAliases, GetRequiredSolidBrush(resources, "WorkspaceBrush"));
        SetAliases(resources, DockAccentAliases, selection);
        SetAliases(resources, DockPanelTabAccentAliases, panelTabAccent);
        SetAliases(resources, DockSurfaceAliases, surface);
        SetAliases(resources, DockHeaderAliases, GetRequiredSolidBrush(resources, "PanelHeaderBrush"));
        SetAliases(resources, DockActiveSurfaceAliases, GetRequiredSolidBrush(resources, "PanelHeaderBrush"));
        SetAliases(resources, DockBorderAliases, GetRequiredSolidBrush(resources, "TransparentBrush"));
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

    private static ThemePalette? ReadCustomizedPalette(UiSettings settings)
    {
        var storedColors = settings.CustomizedColors;
        if (storedColors is not { Count: > 0 })
        {
            return null;
        }

        var fontFamily = settings.CustomizedFontFamily
            ?? ClassicPalette.FontFamily;
        var cornerRadius = settings.CustomizedCornerRadius
            ?? ClassicPalette.CornerRadius;
        ValidateTypography(fontFamily, cornerRadius);
        return new ThemePalette(
            fontFamily,
            cornerRadius,
            MergeColors(storedColors, ClassicPalette.Brushes, rejectUnknownKeys: false));
    }

    private static LegacyTheme ParseStoredTheme(string? value)
    {
        if (string.Equals(value, nameof(LegacyTheme.Modern), StringComparison.OrdinalIgnoreCase))
        {
            return LegacyTheme.Modern;
        }
        if (string.Equals(value, nameof(LegacyTheme.Blue), StringComparison.OrdinalIgnoreCase))
        {
            return LegacyTheme.Blue;
        }
        if (string.Equals(value, "Customized", StringComparison.OrdinalIgnoreCase))
        {
            return LegacyTheme.Customized;
        }
        throw new ThemeValidationException($"'{value}' is not a supported stored UI theme.");
    }

    private async Task PersistActiveProfileAsync(string id, CancellationToken cancellationToken)
    {
        var settings = new UiSettings
        {
            SchemaVersion = 4,
            ActiveThemeId = id,
            UiFontFamily = _fontFamily,
            UiCornerRadius = _cornerRadius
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

    private static ISolidColorBrush GetRequiredSolidBrush(
        global::Avalonia.Controls.IResourceDictionary resources,
        string key)
        => GetRequiredResource<ISolidColorBrush>(resources, key);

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

    internal PluginThemePalette GetResolvedPluginPalette(string pluginId, string surfaceId)
    {
        var tab = _pluginThemes?.Tabs.FirstOrDefault(item =>
            string.Equals(item.PluginId, pluginId, StringComparison.Ordinal));
        var section = tab?.Sections.FirstOrDefault(item =>
            string.Equals(item.SurfaceId, surfaceId, StringComparison.Ordinal));
        if (section is null)
            throw new ThemeValidationException($"Plug-in theme surface '{pluginId}/{surfaceId}' is not declared.");
        return new PluginThemePalette(
            pluginId,
            surfaceId,
            section.Colors.ToDictionary(
                color => color.Id,
                color => TryGetPluginOverride(pluginId, surfaceId, color.Id)
                    ?? ResolvePluginDefault(color, _profiles.Require(_activeThemeId).Profile.CoreColors),
                StringComparer.Ordinal));
    }

    private static string ResolvePluginDefault(
        PluginThemeColorDefinition definition,
        Dictionary<string, string> presetColors)
    {
        if (definition.DefaultColor is { } explicitColor)
        {
            if (!TryNormalizeColor(explicitColor, out var normalized))
                throw new ThemeContractException($"Plug-in theme default '{explicitColor}' is invalid.");
            return normalized;
        }

        var key = definition.DefaultRole switch
        {
            PluginThemeRole.Background => "SurfaceBrush",
            PluginThemeRole.Text => "TextBrush",
            PluginThemeRole.MutedText => "MutedTextBrush",
            PluginThemeRole.Surface => "SurfaceBrush",
            PluginThemeRole.Input => "InputBrush",
            PluginThemeRole.ControlOutline => "ControlOutlineBrush",
            PluginThemeRole.Divider => "PanelDividerBrush",
            PluginThemeRole.Accent => "SelectionBrush",
            PluginThemeRole.AccentText => "SelectionTextBrush",
            PluginThemeRole.Error => "ErrorBrush",
            _ => throw new ThemeContractException($"Plug-in theme role '{definition.DefaultRole}' is unsupported.")
        };
        return presetColors[key];
    }

    private string? TryGetPluginOverride(string pluginId, string surfaceId, string slotId)
        => _pluginOverrides.TryGetValue(pluginId, out var surfaces)
           && surfaces.TryGetValue(surfaceId, out var colors)
           && colors.TryGetValue(slotId, out var color)
            ? color
            : null;

    private static Dictionary<string, string> GetOrCreateSurface(
        Dictionary<string, Dictionary<string, Dictionary<string, string>>> colors,
        string pluginId,
        string surfaceId)
    {
        if (!colors.TryGetValue(pluginId, out var surfaces))
        {
            surfaces = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            colors.Add(pluginId, surfaces);
        }
        if (!surfaces.TryGetValue(surfaceId, out var surface))
        {
            surface = new Dictionary<string, string>(StringComparer.Ordinal);
            surfaces.Add(surfaceId, surface);
        }
        return surface;
    }

    private static Dictionary<string, Dictionary<string, Dictionary<string, string>>> NormalizeStoredPluginColors(
        Dictionary<string, Dictionary<string, Dictionary<string, string>>>? colors)
        => colors is null
            ? new Dictionary<string, Dictionary<string, Dictionary<string, string>>>(StringComparer.Ordinal)
            : NormalizePluginColors(colors.ToDictionary(
                plugin => plugin.Key,
                plugin => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>)plugin.Value.ToDictionary(
                    surface => surface.Key,
                    surface => (IReadOnlyDictionary<string, string>)surface.Value,
                    StringComparer.Ordinal),
                StringComparer.Ordinal));

    private static Dictionary<string, Dictionary<string, Dictionary<string, string>>> NormalizePluginColors(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> colors)
    {
        var result = new Dictionary<string, Dictionary<string, Dictionary<string, string>>>(StringComparer.Ordinal);
        foreach (var (pluginId, surfaces) in colors)
        {
            if (string.IsNullOrWhiteSpace(pluginId))
                throw new ThemeValidationException("Stored plug-in theme contains an empty plug-in identifier.");
            foreach (var (surfaceId, slots) in surfaces)
            {
                if (string.IsNullOrWhiteSpace(surfaceId))
                    throw new ThemeValidationException($"Stored plug-in theme '{pluginId}' contains an empty surface identifier.");
                foreach (var (slotId, value) in slots)
                {
                    if (string.IsNullOrWhiteSpace(slotId) || !TryNormalizeColor(value, out var normalized))
                        throw new ThemeValidationException($"Stored plug-in theme color '{pluginId}/{surfaceId}/{slotId}' is invalid.");
                    GetOrCreateSurface(result, pluginId, surfaceId)[slotId] = normalized;
                }
            }
        }
        return result;
    }

    private static void ValidatePluginOverrides(
        Dictionary<string, Dictionary<string, Dictionary<string, string>>> colors)
        => _ = NormalizeStoredPluginColors(colors);

    private static Dictionary<string, Dictionary<string, Dictionary<string, string>>> CloneMutablePluginColors(
        IReadOnlyDictionary<string, Dictionary<string, Dictionary<string, string>>> colors)
        => colors.ToDictionary(
            plugin => plugin.Key,
            plugin => plugin.Value.ToDictionary(
                surface => surface.Key,
                surface => new Dictionary<string, string>(surface.Value, StringComparer.Ordinal),
                StringComparer.Ordinal),
            StringComparer.Ordinal);

    private static Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> SnapshotPluginColors(
        IReadOnlyDictionary<string, Dictionary<string, Dictionary<string, string>>> colors)
        => colors.ToDictionary(
            plugin => plugin.Key,
            plugin => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>)plugin.Value.ToDictionary(
                surface => surface.Key,
                surface => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(surface.Value, StringComparer.Ordinal),
                StringComparer.Ordinal),
            StringComparer.Ordinal);

    private sealed class UiSettings
    {
        public int SchemaVersion { get; init; } = 1;
        public string? ActiveThemeId { get; init; }
        public string? UiFontFamily { get; init; }
        public double? UiCornerRadius { get; init; }
        public string? Theme { get; init; }
        public Dictionary<string, string>? CustomizedColors { get; init; }
        public string? CustomizedFontFamily { get; init; }
        public double? CustomizedCornerRadius { get; init; }
        public Dictionary<string, Dictionary<string, Dictionary<string, string>>>? PluginColors { get; init; }
    }

    private sealed record ThemePalette(
        string FontFamily,
        double CornerRadius,
        IReadOnlyDictionary<string, string> Brushes);

    private static readonly UiColorDefinition[] Definitions =
    [
        new("WindowBackgroundBrush", "Application background", "General"),
        new("MenuBarBrush", "Top menu bar", "Bars"),
        new("CommandBarBrush", "Toolbar", "Bars"),
        new("CommandControlBrush", "Toolbar controls", "Bars"),
        new("ToolbarGroupSurfaceBrush", "Toolbar group surface", "Bars"),
        new("ToolbarGroupBorderBrush", "Toolbar group border", "Structure"),
        new("ToolbarGroupFooterBrush", "Toolbar group footer", "Bars"),
        new("PageTabBarBrush", "Open page tabs", "Bars"),
        new("StatusBarBrush", "Bottom status bar", "Bars"),
        new("PanelHeaderBrush", "Panel headers", "Bars"),
        new("SurfaceBrush", "Menus, dialogs and surfaces", "Surfaces"),
        new("InputBrush", "Input fields", "Surfaces"),
        new("WorkspaceBrush", "Background around the sheet", "Editor"),
        new("PageBrush", "A4 sheet", "Editor"),
        new("ControlOutlineBrush", "Control outlines", "Structure"),
        new("MenuSeparatorBrush", "Menu separators", "Structure"),
        new("PanelBorderBrush", "Panel borders", "Structure"),
        new("PanelDividerBrush", "Panel dividers", "Structure"),
        new("TextBrush", "Primary text", "Text"),
        new("MutedTextBrush", "Secondary and disabled text", "Text"),
        new("ChromeTextBrush", "Text on bars and toolbar controls", "Text"),
        new("SelectionBrush", "Hover, selection and accent", "Interaction"),
        new("PanelTabAccentBrush", "Selected panel tabs", "Interaction"),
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
    ["DockThemeAccentBrush"];

    private static readonly string[] DockPanelTabAccentAliases =
    ["DockTabActiveIndicatorBrush", "DockTabActiveForegroundBrush"];

    private static readonly string[] DockSurfaceAliases =
    ["DockSurfacePanelBrush", "DockTabBackgroundBrush"];

    private static readonly string[] DockHeaderAliases =
    ["DockSurfaceHeaderBrush"];

    private static readonly string[] DockActiveSurfaceAliases =
    ["DockSurfaceHeaderActiveBrush", "DockTabActiveBackgroundBrush"];

    private static readonly string[] DockBorderAliases =
    ["DockBorderSubtleBrush", "DockSeparatorBrush"];

    private static readonly string[] DockTextAliases =
    ["DockThemeForegroundBrush"];

    private static readonly string[] DockMutedAliases =
    ["DockToolChromeIconBrush", "DockTabForegroundBrush", "DockChromeButtonForegroundBrush"];

    private static readonly ThemePalette ClassicPalette = new(
        "Segoe UI, Arial", 2,
        ThemeProfileStore.ReadBuiltIn("classic.json", ThemeProfileStore.ClassicId).CoreColors);

}
