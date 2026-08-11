using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;

namespace MERD.Infrastructure.Platform;

public sealed class JsonPluginSettingsStore(IAppPaths paths) : IMerdPluginSettingsStore, IMerdPluginValueSettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        MaxDepth = 16
    };

    public async Task<MerdPluginSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(paths.PluginSettingsPath)) return new MerdPluginSettings();
        if (new FileInfo(paths.PluginSettingsPath).Length > 1024L * 1024L)
        {
            throw new InvalidDataException("Plug-in settings are too large.");
        }
        await using var stream = new FileStream(
            paths.PluginSettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read, 16 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var settings = await JsonSerializer.DeserializeAsync<MerdPluginSettings>(stream, Json, cancellationToken)
            .ConfigureAwait(false) ?? throw new InvalidDataException("Plug-in settings are invalid.");
        if (settings.Version is < 1 or > 2) throw new InvalidDataException($"Unsupported plug-in settings version {settings.Version}.");
        settings.Version = 2;
        settings.Enabled = new Dictionary<string, bool>(settings.Enabled ?? [], StringComparer.Ordinal);
        settings.TrustedPackageHashes = new Dictionary<string, string>(settings.TrustedPackageHashes ?? [], StringComparer.Ordinal);
        settings.Values = (settings.Values ?? [])
            .ToDictionary(
                item => item.Key,
                item => new Dictionary<string, string?>(item.Value ?? [], StringComparer.Ordinal),
                StringComparer.Ordinal);
        if (settings.Enabled.Keys.Any(id => !MerdIdentifiers.IsValid(id) && !MerdIdentifiers.IsLegacyValid(id)))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid identifier.");
        }
        if (settings.Enabled.Count > 1_000 || settings.TrustedPackageHashes.Count > 1_000 || settings.Values.Count > 1_000)
        {
            throw new InvalidDataException("Plug-in settings contain too many entries.");
        }
        if (settings.Values.Any(item =>
                (!MerdIdentifiers.IsValid(item.Key) && !MerdIdentifiers.IsLegacyValid(item.Key))
                || item.Value.Count > 1_000
                || item.Value.Any(setting => !IsValidValueKey(setting.Key) || setting.Value?.Length > 1_048_576)))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid namespaced value.");
        }
        if (settings.TrustedPackageHashes.Any(item => !MerdIdentifiers.IsValid(item.Key)
            && !MerdIdentifiers.IsLegacyValid(item.Key)
            || item.Value.Length != 64
            || item.Value.Any(character => !Uri.IsHexDigit(character))))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid trust fingerprint.");
        }
        return settings;
    }

    public async Task<string?> GetValueAsync(
        string pluginId,
        string key,
        CancellationToken cancellationToken = default)
    {
        ValidateValueKey(pluginId, key);
        var settings = await LoadAsync(cancellationToken).ConfigureAwait(false);
        return settings.Values.TryGetValue(pluginId, out var values)
            && values.TryGetValue(key, out var value)
            ? value
            : null;
    }

    public async Task SetValueAsync(
        string pluginId,
        string key,
        string? value,
        CancellationToken cancellationToken = default)
    {
        ValidateValueKey(pluginId, key);
        var settings = await LoadAsync(cancellationToken).ConfigureAwait(false);
        if (!settings.Values.TryGetValue(pluginId, out var values))
        {
            values = new Dictionary<string, string?>(StringComparer.Ordinal);
            settings.Values.Add(pluginId, values);
        }

        if (value is null) values.Remove(key);
        else values[key] = value;
        await SaveAsync(settings, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(MerdPluginSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var path = Path.GetFullPath(paths.PluginSettingsPath);
        var directory = Path.GetDirectoryName(path) ?? throw new InvalidOperationException("Invalid settings path.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, settings, Json, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static void ValidateValueKey(string pluginId, string key)
    {
        if (!MerdIdentifiers.IsValid(pluginId) && !MerdIdentifiers.IsLegacyValid(pluginId))
        {
            throw new ArgumentException("The plug-in identifier is invalid.", nameof(pluginId));
        }
        if (!IsValidValueKey(key))
        {
            throw new ArgumentException("The plug-in setting key is invalid.", nameof(key));
        }
    }

    private static bool IsValidValueKey(string key)
        => !string.IsNullOrWhiteSpace(key)
            && key.Length <= 256
            && !key.Contains('\n')
            && !key.Contains('\r');
}
