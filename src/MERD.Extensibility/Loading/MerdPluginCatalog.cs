using MERD.Extensibility.Contracts;

namespace MERD.Extensibility.Loading;

public sealed class MerdPluginCatalog : IMerdPluginCatalog
{
    private readonly IMerdPluginSettingsStore _store;
    private readonly MerdPluginSettings _settings;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private MerdPluginCatalogEntry[] _entries;
    private bool _disposed;

    internal MerdPluginCatalog(
        IEnumerable<MerdPluginCatalogEntry> entries,
        MerdPluginSettings settings,
        IMerdPluginSettingsStore store)
    {
        _entries = entries.OrderBy(entry => entry.Metadata.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        _settings = settings;
        _store = store;
    }

    public IReadOnlyList<MerdPluginCatalogEntry> Entries => _entries;

    public async Task SetEnabledAsync(string pluginId, bool enabled, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_entries.Any(entry => string.Equals(entry.Metadata.Id, pluginId, StringComparison.Ordinal)))
        {
            throw new KeyNotFoundException($"Plug-in '{pluginId}' is not installed.");
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = _entries.Single(item => string.Equals(item.Metadata.Id, pluginId, StringComparison.Ordinal));
            var trustedHash = entry.Origin == MerdPluginOrigin.External && enabled
                ? ExternalPluginTrust.ComputeHash(entry.PackagePath)
                : null;
            var hadEnabled = _settings.Enabled.TryGetValue(pluginId, out var previousEnabled);
            var hadHash = _settings.TrustedPackageHashes.TryGetValue(pluginId, out var previousHash);
            _settings.Enabled[pluginId] = enabled;
            if (entry.Origin == MerdPluginOrigin.External)
            {
                if (enabled)
                {
                    _settings.TrustedPackageHashes[pluginId] = trustedHash!;
                }
                else
                {
                    _settings.TrustedPackageHashes.Remove(pluginId);
                }
            }
            try
            {
                await _store.SaveAsync(_settings, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (hadEnabled) _settings.Enabled[pluginId] = previousEnabled;
                else _settings.Enabled.Remove(pluginId);
                if (hadHash) _settings.TrustedPackageHashes[pluginId] = previousHash!;
                else _settings.TrustedPackageHashes.Remove(pluginId);
                throw;
            }
            _entries = _entries.Select(entry => string.Equals(entry.Metadata.Id, pluginId, StringComparison.Ordinal)
                    ? entry with { ConfiguredEnabled = enabled }
                    : entry)
                .ToArray();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writeLock.Dispose();
        if (_store is IDisposable disposableStore) disposableStore.Dispose();
        GC.SuppressFinalize(this);
    }
}
