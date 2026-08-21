using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;

namespace MERD.Infrastructure.Platform;

public sealed class JsonPluginSettingsStore(IAppPaths paths) :
    IMerdPluginSettingsStore, IMerdPluginValueSettingsStore, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        MaxDepth = 16
    };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MerdPluginSettings? _cached;
    private bool _disposed;

    public async Task<MerdPluginSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Clone(await LoadCoreAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<MerdPluginSettings> LoadCoreAsync(CancellationToken cancellationToken)
    {
        if (_cached is not null) return _cached;
        if (!File.Exists(paths.PluginSettingsPath)) return _cached = new MerdPluginSettings();
        if (new FileInfo(paths.PluginSettingsPath).Length > 1024L * 1024L)
        {
            throw new InvalidDataException("Plug-in settings are too large.");
        }
        await using var stream = new FileStream(
            paths.PluginSettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read, 16 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var settings = await JsonSerializer.DeserializeAsync<MerdPluginSettings>(stream, Json, cancellationToken)
            .ConfigureAwait(false) ?? throw new InvalidDataException("Plug-in settings are invalid.");
        ValidateAndNormalize(settings);
        return _cached = settings;
    }

    private static void ValidateAndNormalize(MerdPluginSettings settings)
    {
        if (settings.Version is < 1 or > 2) throw new InvalidDataException($"Unsupported plug-in settings version {settings.Version}.");
        settings.Version = 2;
        settings.Enabled = new Dictionary<string, bool>(settings.Enabled ?? [], StringComparer.Ordinal);
        settings.TrustedPackageHashes = new Dictionary<string, string>(settings.TrustedPackageHashes ?? [], StringComparer.Ordinal);
        settings.Values = (settings.Values ?? [])
            .ToDictionary(
                item => item.Key,
                item => new Dictionary<string, string?>(item.Value ?? [], StringComparer.Ordinal),
                StringComparer.Ordinal);
        settings.LoadOrder = new Dictionary<string, int>(settings.LoadOrder ?? [], StringComparer.Ordinal);
        if (settings.Enabled.Keys.Any(id => !MerdIdentifiers.IsValid(id)))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid identifier.");
        }
        if (settings.Enabled.Count > 1_000
            || settings.TrustedPackageHashes.Count > 1_000
            || settings.Values.Count > 1_000
            || settings.LoadOrder.Count > 1_000)
        {
            throw new InvalidDataException("Plug-in settings contain too many entries.");
        }
        if (settings.LoadOrder.Any(item => !MerdIdentifiers.IsValid(item.Key) || item.Value <= 0))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid load order.");
        }
        if (settings.Values.Any(item =>
                !MerdIdentifiers.IsValid(item.Key)
                || item.Value.Count > 1_000
                || item.Value.Any(setting => !IsValidValueKey(setting.Key) || setting.Value?.Length > 1_048_576)))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid namespaced value.");
        }
        if (settings.TrustedPackageHashes.Any(item => !MerdIdentifiers.IsValid(item.Key)
            || item.Value.Length != 64
            || item.Value.Any(character => !Uri.IsHexDigit(character))))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid trust fingerprint.");
        }
    }

    public async Task<string?> GetValueAsync(
        string pluginId,
        string key,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateValueKey(pluginId, key);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = await LoadCoreAsync(cancellationToken).ConfigureAwait(false);
            return settings.Values.TryGetValue(pluginId, out var values)
                && values.TryGetValue(key, out var value)
                ? value
                : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetValueAsync(
        string pluginId,
        string key,
        string? value,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateValueKey(pluginId, key);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = await LoadCoreAsync(cancellationToken).ConfigureAwait(false);
            if (!settings.Values.TryGetValue(pluginId, out var values))
            {
                values = new Dictionary<string, string?>(StringComparer.Ordinal);
                settings.Values.Add(pluginId, values);
            }

            if (value is null) values.Remove(key);
            else values[key] = value;
            await SaveCoreAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(MerdPluginSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await LoadCoreAsync(cancellationToken).ConfigureAwait(false);


            current.Version = settings.Version;
            current.Enabled = new Dictionary<string, bool>(settings.Enabled, StringComparer.Ordinal);
            current.TrustedPackageHashes = new Dictionary<string, string>(
                settings.TrustedPackageHashes, StringComparer.Ordinal);
            current.Values = settings.Values.ToDictionary(
                item => item.Key,
                item => new Dictionary<string, string?>(item.Value, StringComparer.Ordinal),
                StringComparer.Ordinal);
            current.LoadOrder = new Dictionary<string, int>(settings.LoadOrder, StringComparer.Ordinal);
            await SaveCoreAsync(current, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveCoreAsync(MerdPluginSettings settings, CancellationToken cancellationToken)
    {
        _cached = settings;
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

    private static MerdPluginSettings Clone(MerdPluginSettings settings)
        => new()
        {
            Version = settings.Version,
            Enabled = new Dictionary<string, bool>(settings.Enabled, StringComparer.Ordinal),
            TrustedPackageHashes = new Dictionary<string, string>(
                settings.TrustedPackageHashes, StringComparer.Ordinal),
            Values = settings.Values.ToDictionary(
                item => item.Key,
                item => new Dictionary<string, string?>(item.Value, StringComparer.Ordinal),
                StringComparer.Ordinal),
            LoadOrder = new Dictionary<string, int>(settings.LoadOrder, StringComparer.Ordinal)
        };

    private static void ValidateValueKey(string pluginId, string key)
    {
        if (!MerdIdentifiers.IsValid(pluginId))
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _gate.Dispose();
        GC.SuppressFinalize(this);
    }
}
