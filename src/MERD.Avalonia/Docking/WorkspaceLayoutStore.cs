using System.Text.Json;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Persists only the generic MERD workspace model. Dock.Avalonia's runtime graph
/// never crosses this boundary and can therefore be replaced without changing the
/// saved contract.
/// </summary>
public sealed class WorkspaceLayoutStore
{
    private const long MaximumFileSize = 4L * 1024L * 1024L;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow
    };

    private readonly string _path;

    public WorkspaceLayoutStore(string? path = null)
    {
        _path = path ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MERD",
            "workspace-layout.json");
    }

    public string Path => _path;

    public WorkspaceLayoutState? Load()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var info = new FileInfo(_path);
            if (info.Length <= 0 || info.Length > MaximumFileSize) return null;
            return WorkspaceLayoutSerializer.TryDeserialize(
                File.ReadAllText(_path),
                out var state)
                ? state
                : null;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or InvalidDataException)
        {
            return null;
        }
    }

    public bool Save(WorkspaceLayoutState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        try
        {
            var directory = System.IO.Path.GetDirectoryName(_path);
            if (string.IsNullOrWhiteSpace(directory)) return false;
            Directory.CreateDirectory(directory);
            var temporaryPath = _path + ".tmp";
            File.WriteAllText(temporaryPath, WorkspaceLayoutSerializer.Serialize(state));
            File.Move(temporaryPath, _path, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
