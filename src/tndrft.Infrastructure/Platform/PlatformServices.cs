using tndrft.Application.Abstractions;

namespace tndrft.Infrastructure.Platform;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class AppPaths : IAppPaths
{
    public AppPaths(string storageNamespace)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageNamespace);
        if (Path.GetFileName(storageNamespace) != storageNamespace)
            throw new ArgumentException("The storage namespace must be one path segment.", nameof(storageNamespace));
        ApplicationDataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            storageNamespace);
    }

    public string ApplicationDataDirectory { get; }
    public string LogsDirectory => Path.Combine(ApplicationDataDirectory, "Logs");
    public string CacheDirectory => Path.Combine(ApplicationDataDirectory, "Cache");
    public string PluginsDirectory => Path.Combine(ApplicationDataDirectory, "Plugins");
    public string PluginSettingsPath => Path.Combine(ApplicationDataDirectory, "plugin-settings.json");
    public string UiSettingsPath => Path.Combine(ApplicationDataDirectory, "ui-settings.json");
    public string ThemesDirectory => Path.Combine(ApplicationDataDirectory, "Themes");
    public string WorkspaceLayoutPath => Path.Combine(ApplicationDataDirectory, "workspace-layout.json");
    public string ToolbarLayoutPath => Path.Combine(ApplicationDataDirectory, "toolbar-layout.json");
    public string WorkspacePageTabsPath => Path.Combine(ApplicationDataDirectory, "workspace-page-tabs.json");
    public string RecoveryDirectory => Path.Combine(ApplicationDataDirectory, "Recovery");
    public string WorkspacesDirectory => Path.Combine(ApplicationDataDirectory, "Workspaces");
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
