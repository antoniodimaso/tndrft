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
        _settings = settings;
        _store = store;
        _entries = OrderEntries(entries, settings.LoadOrder);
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

    public async Task SetLoadOrderAsync(
        IReadOnlyList<string> orderedPluginIds,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(orderedPluginIds);

        var installedIds = _entries.Select(entry => entry.Metadata.Id).ToHashSet(StringComparer.Ordinal);
        if (orderedPluginIds.Count != installedIds.Count
            || orderedPluginIds.Any(id => !installedIds.Contains(id))
            || orderedPluginIds.Distinct(StringComparer.Ordinal).Count() != orderedPluginIds.Count)
        {
            throw new ArgumentException("The load order must contain every installed plug-in exactly once.", nameof(orderedPluginIds));
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var previous = new Dictionary<string, int>(_settings.LoadOrder, StringComparer.Ordinal);
            foreach (var pluginId in installedIds) _settings.LoadOrder.Remove(pluginId);
            for (var index = 0; index < orderedPluginIds.Count; index++)
            {
                _settings.LoadOrder[orderedPluginIds[index]] = index + 1;
            }

            try
            {
                await _store.SaveAsync(_settings, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                _settings.LoadOrder.Clear();
                foreach (var item in previous) _settings.LoadOrder[item.Key] = item.Value;
                throw;
            }

            _entries = OrderEntries(_entries, _settings.LoadOrder);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static MerdPluginCatalogEntry[] OrderEntries(
        IEnumerable<MerdPluginCatalogEntry> entries,
        Dictionary<string, int> loadOrder)
        => entries
            .OrderBy(entry => loadOrder.TryGetValue(entry.Metadata.Id, out var order) ? order : int.MaxValue)
            .ThenBy(entry => entry.Metadata.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Metadata.Id, StringComparer.Ordinal)
            .Select((entry, index) => entry with { LoadOrder = index + 1 })
            .ToArray();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writeLock.Dispose();
        if (_store is IDisposable disposableStore) disposableStore.Dispose();
        GC.SuppressFinalize(this);
    }
}
