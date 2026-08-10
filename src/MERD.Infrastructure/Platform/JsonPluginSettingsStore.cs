using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;

namespace MERD.Infrastructure.Platform;

public sealed class JsonPluginSettingsStore(IAppPaths paths) : IMerdPluginSettingsStore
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
        if (settings.Enabled.Keys.Any(id => !MerdIdentifiers.IsValid(id) && !MerdIdentifiers.IsLegacyValid(id)))
        {
            throw new InvalidDataException("Plug-in settings contain an invalid identifier.");
        }
        if (settings.Enabled.Count > 1_000 || settings.TrustedPackageHashes.Count > 1_000)
        {
            throw new InvalidDataException("Plug-in settings contain too many entries.");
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
}
