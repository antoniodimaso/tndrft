using System.Text.Json;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Persists only the generic workspace model. Dock.Avalonia's runtime graph
/// never crosses this boundary and can therefore be replaced without changing the
/// saved contract.
/// </summary>
public sealed class WorkspaceLayoutStore : IDisposable
{
    private const long MaximumFileSize = 4L * 1024L * 1024L;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow
    };

    private readonly string _path;
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    public WorkspaceLayoutStore(string? path = null)
    {
        _path = path ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MERD",
            "workspace-layout.json");
    }

    public string Path => _path;

    public async Task<WorkspaceLayoutState?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return null;
        var info = new FileInfo(_path);
        if (info.Length <= 0 || info.Length > MaximumFileSize)
            throw new WorkspacePersistenceException($"Workspace layout '{_path}' has an invalid size.");
        string json;
        try { json = await File.ReadAllTextAsync(_path, cancellationToken).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new WorkspacePersistenceException($"Workspace layout '{_path}' could not be read.", exception);
        }
        if (!WorkspaceLayoutSerializer.TryDeserialize(json, out var state))
            throw new WorkspacePersistenceException($"Workspace layout '{_path}' is invalid.");
        return state;
    }

    public async Task SaveAsync(WorkspaceLayoutState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
        var directory = System.IO.Path.GetDirectoryName(_path);
        if (string.IsNullOrWhiteSpace(directory))
            throw new WorkspacePersistenceException("The workspace layout path has no parent directory.");
        var temporaryPath = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(
                temporaryPath,
                WorkspaceLayoutSerializer.Serialize(state),
                cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new WorkspacePersistenceException($"Workspace layout '{_path}' could not be saved.", exception);
        }
        finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
        }
        finally { _saveGate.Release(); }
    }

    public void Dispose() => _saveGate.Dispose();
}
