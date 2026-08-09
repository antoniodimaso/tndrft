using System.Text.Json;
using MERD.Application.Abstractions;

namespace MERD.Plugin.Navigation;

internal sealed class NavigationExpansionStore(IAppPaths paths) : IDisposable
{
    private const long MaximumBytes = 2L * 1024L * 1024L;
    private readonly string _path = Path.Combine(
        Path.GetDirectoryName(paths.PluginSettingsPath) ?? AppContext.BaseDirectory,
        "navigation-state.json");
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<Dictionary<Guid, HashSet<Guid>>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path)) return [];
            if (new FileInfo(_path).Length > MaximumBytes)
                throw new InvalidDataException("Navigation state is too large.");

            await using var stream = new FileStream(
                _path, FileMode.Open, FileAccess.Read, FileShare.Read, 16 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var stored = await JsonSerializer.DeserializeAsync<Dictionary<Guid, List<Guid>>>(
                stream, cancellationToken: cancellationToken).ConfigureAwait(false) ?? [];
            return Normalize(stored);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(
        IReadOnlyDictionary<Guid, HashSet<Guid>> states,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(states);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var stored = states
                .Where(item => item.Key != Guid.Empty && item.Value.Count > 0)
                .OrderBy(item => item.Key)
                .Take(100)
                .ToDictionary(
                    item => item.Key,
                    item => item.Value.Where(id => id != Guid.Empty).Distinct().Order().Take(10_000).ToList());
            await using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, stored, cancellationToken: cancellationToken)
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

    private static Dictionary<Guid, HashSet<Guid>> Normalize(Dictionary<Guid, List<Guid>> stored)
        => stored
            .Where(item => item.Key != Guid.Empty)
            .Take(100)
            .ToDictionary(
                item => item.Key,
                item => item.Value.Where(id => id != Guid.Empty).Take(10_000).ToHashSet());

    public void Dispose() => _gate.Dispose();
}
