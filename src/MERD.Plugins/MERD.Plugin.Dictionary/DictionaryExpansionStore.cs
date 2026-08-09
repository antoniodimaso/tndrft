using System.Text.Json;
using MERD.Application.Abstractions;

namespace MERD.Plugin.Dictionary;

internal sealed class DictionaryExpansionStore(IAppPaths paths) : IDisposable
{
    private const long MaximumBytes = 2L * 1024L * 1024L;
    private readonly string _path = Path.Combine(
        Path.GetDirectoryName(paths.PluginSettingsPath) ?? AppContext.BaseDirectory,
        "dictionary-state.json");
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<Dictionary<Guid, HashSet<string>>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path)) return [];
            if (new FileInfo(_path).Length > MaximumBytes)
                throw new InvalidDataException("Dictionary state is too large.");
            await using var stream = new FileStream(
                _path, FileMode.Open, FileAccess.Read, FileShare.Read, 16 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var stored = await JsonSerializer.DeserializeAsync<Dictionary<Guid, List<string>>>(
                stream, cancellationToken: cancellationToken).ConfigureAwait(false) ?? [];
            return stored
                .Where(item => item.Key != Guid.Empty)
                .Take(100)
                .ToDictionary(
                    item => item.Key,
                    item => item.Value.Where(value => !string.IsNullOrWhiteSpace(value))
                        .Select(value => value.Trim())
                        .Distinct(StringComparer.CurrentCultureIgnoreCase)
                        .Take(100)
                        .ToHashSet(StringComparer.CurrentCultureIgnoreCase));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(
        IReadOnlyDictionary<Guid, HashSet<string>> states,
        CancellationToken cancellationToken = default)
    {
        var snapshot = states
            .Where(item => item.Key != Guid.Empty && item.Value.Count > 0)
            .OrderBy(item => item.Key)
            .Take(100)
            .ToDictionary(
                item => item.Key,
                item => item.Value.Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.CurrentCultureIgnoreCase)
                    .Order(StringComparer.CurrentCultureIgnoreCase)
                    .Take(100)
                    .ToList());

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            await using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            _gate.Release();
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public void Dispose() => _gate.Dispose();
}
