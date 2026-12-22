using System.Text.Json;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Registry;
using tndrft.Extensibility.Contracts;
using tndrft.Plugin.SDK;
using static tndrft.Avalonia.Services.ThemePaletteResolver;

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
    private readonly AvaloniaThemeResources _resourceTarget;
    private readonly ThemeProfileStore _profiles;
    private ResolvedThemePalette _activePalette;
    private ResolvedThemePalette? _previewPalette;
    private string _fontFamily = "Segoe UI, Arial";
    private double _cornerRadius = 4;

    private PluginThemeCatalog? _pluginThemes;

    public UiThemeService(IAppPaths paths)
        : this(GetApplicationResources(), paths.UiSettingsPath, paths.ThemesDirectory, Dispatcher.UIThread)
    {
    }

    internal UiThemeService(IResourceDictionary resources, string settingsPath)
        : this(resources, settingsPath, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "Themes"),
            Dispatcher.CurrentDispatcher)
    {
    }

    private UiThemeService(IResourceDictionary resources, string settingsPath, string themesDirectory, Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        _resourceTarget = new AvaloniaThemeResources(resources, dispatcher);
        _settingsPath = Path.GetFullPath(settingsPath);
        _profiles = new ThemeProfileStore(themesDirectory);
        _activePalette = Resolve(_profiles.Require(ThemeProfileStore.ClassicId).Profile, _fontFamily, _cornerRadius);
    }

    public event EventHandler? ThemeChanged;

    public string CurrentThemeId => _activePalette.ProfileId;
    public IReadOnlyList<ThemeProfileEntry> ThemeProfiles => _profiles.Entries;
    public ThemeProfileEntry RequireProfile(string id) => _profiles.Require(id);

    public static IReadOnlyList<UiColorDefinition> ColorDefinitions => ThemePaletteResolver.ColorDefinitions;

    internal IReadOnlyList<PluginThemeTabDefinition> PluginThemeTabs => _pluginThemes?.Tabs ?? [];

    internal void ConfigurePluginAppearances(IReadOnlyPluginRegistry plugins, IPluginCatalog catalog)
    {
        _resourceTarget.Dispatcher.VerifyAccess();
        _pluginThemes = new PluginThemeCatalog(plugins, catalog);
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
            await ApplyStoredProfileAsync(ThemeProfileStore.ClassicId, cancellationToken).ConfigureAwait(false);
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
            await ApplyStoredProfileAsync(settings.ActiveThemeId
                ?? throw new ThemeValidationException("UI settings omit the active theme ID."), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var requiresAppearanceReset = settings.SchemaVersion < 3;
        var customizedPalette = requiresAppearanceReset ? null : ReadCustomizedPalette(settings);
        var pluginOverrides = NormalizeStoredPluginColors(requiresAppearanceReset ? null : settings.PluginColors);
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
                PluginColors = pluginOverrides
            };
            if (!_profiles.Contains("custom"))
                await _profiles.SaveAsync(migrated, cancellationToken).ConfigureAwait(true);
            else if (!string.Equals(
                JsonSerializer.Serialize(_profiles.Require("custom").Profile, SettingsJson),
                JsonSerializer.Serialize(migrated, SettingsJson), StringComparison.Ordinal))
                throw new ThemeValidationException("An interrupted theme migration conflicts with the existing Custom profile.");
        }
        await ApplyProfileAsync(migratedId, cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyStoredProfileAsync(string id, CancellationToken cancellationToken)
    {
        var profile = _profiles.Require(id).Profile;
        await _resourceTarget.Dispatcher.InvokeAsync(() => ApplyProfileInMemory(profile),
            DispatcherPriority.Normal, cancellationToken);
    }

    public async Task ApplyProfileAsync(string id, CancellationToken cancellationToken = default)
    {
        var commit = await PrepareProfileCommitAsync(_profiles.Require(id).Profile, cancellationToken).ConfigureAwait(false);
        await PersistActiveProfileAsync(id, cancellationToken).ConfigureAwait(false);
        await _resourceTarget.Dispatcher.InvokeAsync(commit);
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
        ThemeProfileStore.Validate(profile);
        profile = ThemeProfileStore.Copy(profile, profile.Id, profile.Name);
        var commit = await PrepareProfileCommitAsync(profile, cancellationToken).ConfigureAwait(false);
        var previous = _profiles.Contains(profile.Id) ? _profiles.Require(profile.Id).Profile : null;
        await _profiles.SaveAsync(profile, cancellationToken).ConfigureAwait(false);
        try
        {
            await PersistActiveProfileAsync(profile.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception) || exception is OperationCanceledException)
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
        await _resourceTarget.Dispatcher.InvokeAsync(commit);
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
        var wasActive = CurrentThemeId == id;
        if (wasActive)
            await ApplyProfileAsync(ThemeProfileStore.ClassicId, cancellationToken).ConfigureAwait(true);
        try
        {
            await _profiles.DeleteAsync(id, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception) || exception is OperationCanceledException)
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
        var palette = ThemePaletteResolver.Resolve(profile, _fontFamily, _cornerRadius);
        CommitPalette(palette, _resourceTarget.Prepare(palette));
    }

    internal void PreviewProfile(ThemeProfile draft)
    {
        var palette = ThemePaletteResolver.Resolve(draft, _fontFamily, _cornerRadius);
        _resourceTarget.Prepare(palette)();
        _previewPalette = palette;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void CancelPreview()
    {
        if (_previewPalette is null) return;
        CommitPalette(_activePalette, _resourceTarget.Prepare(_activePalette));
    }

    private async Task<Action> PrepareProfileCommitAsync(ThemeProfile profile, CancellationToken cancellationToken)
    {
        var palette = ThemePaletteResolver.Resolve(profile, _fontFamily, _cornerRadius);
        return await _resourceTarget.Dispatcher.InvokeAsync(() =>
        {
            var applyResources = _resourceTarget.Prepare(palette);
            return (Action)(() => CommitPalette(palette, applyResources));
        }, DispatcherPriority.Normal, cancellationToken);
    }

    private void CommitPalette(ResolvedThemePalette palette, Action applyResources)
    {
        applyResources();
        _activePalette = palette;
        _previewPalette = null;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private ResolvedThemePalette VisiblePalette => _previewPalette ?? _activePalette;

    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> GetResolvedPluginColors()
    {
        var palette = VisiblePalette;
        return _pluginThemes is null
            ? palette.PluginOverrides
            : _pluginThemes.Tabs.ToDictionary(tab => tab.PluginId,
                tab => ThemePaletteResolver.ResolvePlugin(palette, tab), StringComparer.Ordinal);
    }

    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> GetPluginBaseColors(string baseId, string pluginId)
    {
        var profile = _profiles.Require(baseId).Profile;
        var tab = _pluginThemes?.Tabs.FirstOrDefault(item =>
            string.Equals(item.PluginId, pluginId, StringComparison.Ordinal))
            ?? throw new ThemeValidationException($"Plug-in theme '{pluginId}' is not available.");
        var palette = ThemePaletteResolver.Resolve(profile, _fontFamily, _cornerRadius);
        return ThemePaletteResolver.ResolvePlugin(palette, tab);
    }

    internal IReadOnlyDictionary<string, string> CreateEditorPalette()
        => ThemePaletteResolver.CreateEditorPalette(VisiblePalette.CoreColors);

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
        => ThemePaletteResolver.ToHex(color);

    public static bool TryNormalizeColor(string? value, out string normalized)
        => ThemePaletteResolver.TryNormalizeColor(value, out normalized);


    private static Dictionary<string, string> MergeLegacyColors(
        Dictionary<string, string> colors,
        IReadOnlyDictionary<string, string> classicColors)
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in ColorDefinitions)
        {
            if (!colors.TryGetValue(definition.Key, out var candidate))
            {
                merged[definition.Key] = classicColors[definition.Key];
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
            MergeLegacyColors(storedColors, ClassicPalette.Brushes));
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


    private static IResourceDictionary GetApplicationResources()
        => global::Avalonia.Application.Current?.Resources
            ?? throw new ThemeContractException("Application resources are not available.");

    internal PluginThemePalette GetResolvedPluginPalette(string pluginId, string surfaceId)
    {
        var tab = _pluginThemes?.Tabs.FirstOrDefault(item =>
            string.Equals(item.PluginId, pluginId, StringComparison.Ordinal));
        var section = tab?.Sections.FirstOrDefault(item =>
            string.Equals(item.SurfaceId, surfaceId, StringComparison.Ordinal))
            ?? throw new ThemeValidationException($"Plug-in theme surface '{pluginId}/{surfaceId}' is not declared.");
        return new PluginThemePalette(
            pluginId, surfaceId, ThemePaletteResolver.ResolvePluginSection(VisiblePalette, pluginId, section));
    }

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


    private static readonly ThemePalette ClassicPalette = new(
        "Segoe UI, Arial", 2,
        ThemeProfileStore.ReadBuiltIn("classic.json", ThemeProfileStore.ClassicId).CoreColors);

}
