using MERD.Application.Abstractions;

namespace MERD.Infrastructure.Platform;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class AppPaths : IAppPaths
{
    private readonly string _root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MERD");

    public string LogsDirectory => Path.Combine(_root, "Logs");
    public string CacheDirectory => Path.Combine(_root, "Cache");
    public string PluginsDirectory => Path.Combine(_root, "Plugins");
    public string PluginSettingsPath => Path.Combine(_root, "plugin-settings.json");
    public string RecoveryDirectory => Path.Combine(_root, "Recovery");
    public string WorkspacesDirectory => Path.Combine(_root, "Workspaces");
}

public sealed class LocalAssetFileReader : IAssetFileReader
{
    private const long MaximumAssetBytes = 100L * 1024L * 1024L;

    public async Task<AssetFileContent> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Asset file not found.", path);
        if (info.Length > MaximumAssetBytes) throw new InvalidDataException("The asset exceeds the 100 MiB limit.");
        var data = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return new AssetFileContent(Path.GetFileName(path), GetMediaType(path), data);
    }

    private static string GetMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream"
    };
}
