using System.Text.Json;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Docking;

public readonly record struct FloatingBounds(double? X, double? Y, double Width, double Height);

public sealed class ToolPanelState
{
    public ToolPanelPlacement Placement { get; set; }
    public ToolPanelPlacement LastDockedPlacement { get; set; }
    public double Size { get; set; }
    public FloatingBounds? FloatingBounds { get; set; }
}

internal sealed class ToolPanelLayoutStore(IErrorHandler errors)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MERD",
        "workspace-layout.json");

    public Dictionary<string, ToolPanelState> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new(StringComparer.Ordinal);
            var info = new FileInfo(_path);
            if (info.Length > 1024L * 1024L)
                throw new InvalidDataException("The workspace layout file is too large.");
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<Dictionary<string, ToolPanelState>>(json, JsonOptions)
                ?? new Dictionary<string, ToolPanelState>(StringComparer.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            errors.Report(exception, "load workspace panel layout", notifyUser: false);
            return new Dictionary<string, ToolPanelState>(StringComparer.Ordinal);
        }
    }

    public void Save(IReadOnlyDictionary<string, ToolPanelState> state)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(directory);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors.Report(exception, "save workspace panel layout", notifyUser: false);
        }
    }
}
