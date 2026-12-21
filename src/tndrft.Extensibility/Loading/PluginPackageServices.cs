using System.Text.Json;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Contracts;
using tndrft.Plugin.SDK;

namespace tndrft.Extensibility.Loading;

internal static class PluginManifestReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 32
    };

    public static PluginManifest Read(string packagePath, PluginOrigin origin)
    {
        var manifestPath = Path.Combine(packagePath, "plugin.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("Plug-in manifest is missing.", manifestPath);
        if (new FileInfo(manifestPath).Length > 1024L * 1024L)
            throw new InvalidDataException("Plug-in manifest is too large.");
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), Json)
            ?? throw new InvalidDataException("Plug-in manifest is invalid.");
        manifest.Validate(packagePath, origin);
        return manifest;
    }
}

internal sealed class PluginCacheCleanupException(string path, Exception innerException)
    : IOException($"Could not clean the verified plug-in cache artifact '{path}'.", innerException);

internal sealed class VerifiedPluginCache
{
    private readonly string _root;
    private readonly IClock _clock;
    public VerifiedPluginCache(
        string root,
        IClock clock,
        Action<Exception, string>? _)
    {
        _root = Path.GetFullPath(root);
        _clock = clock;
    }

    public string Prepare(
        string packagePath,
        string pluginId,
        string trustedHash,
        CancellationToken cancellationToken)
    {
        if (trustedHash.Length != 64 || trustedHash.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidDataException("The trusted plug-in fingerprint is invalid.");
        if (!ExternalIdentifierPolicy.IsValid(pluginId))
            throw new InvalidDataException($"Invalid plug-in identifier '{pluginId}'.");

        var pluginCache = Path.Combine(_root, pluginId);
        var destination = Path.Combine(pluginCache, trustedHash.ToUpperInvariant());
        Directory.CreateDirectory(pluginCache);
        if (Directory.Exists(destination))
        {
            if (string.Equals(ExternalPluginTrust.ComputeHash(destination), trustedHash, StringComparison.OrdinalIgnoreCase))
            {
                Directory.SetLastWriteTimeUtc(destination, _clock.UtcNow.UtcDateTime);
                Cleanup(pluginCache, destination);
                return destination;
            }
            Directory.Delete(destination, recursive: true);
        }

        var temporary = Path.Combine(pluginCache, $".{trustedHash}.{Guid.NewGuid():N}.tmp");
        try
        {
            ExternalPluginTrust.CopyVerifiedPackage(packagePath, temporary, trustedHash, cancellationToken);
            try
            {
                Directory.Move(temporary, destination);
            }
            catch (IOException) when (Directory.Exists(destination)
                && string.Equals(ExternalPluginTrust.ComputeHash(destination), trustedHash, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Delete(temporary, recursive: true);
            }
            Cleanup(pluginCache, destination);
            return destination;
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    private void Cleanup(string pluginCache, string activePath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string[] stale;
        try
        {
            stale = Directory.EnumerateDirectories(pluginCache)
                .Where(path => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(activePath), comparison))
                .Where(path => !path.EndsWith(".tmp", comparison))
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .Skip(1)
                .ToArray();
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            throw new PluginCacheCleanupException(pluginCache, exception);
        }

        foreach (var path in stale) DeleteArtifact(path);
        var cutoff = _clock.UtcNow.UtcDateTime.AddDays(-1);
        try
        {
            foreach (var path in Directory.EnumerateDirectories(pluginCache, "*.tmp", SearchOption.TopDirectoryOnly))
                if (Directory.GetLastWriteTimeUtc(path) < cutoff) DeleteArtifact(path);
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            throw new PluginCacheCleanupException(pluginCache, exception);
        }
    }

    private static void DeleteArtifact(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            throw new PluginCacheCleanupException(path, exception);
        }
    }
}
