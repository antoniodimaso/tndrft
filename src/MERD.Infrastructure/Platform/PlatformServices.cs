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

    public string AutosaveDirectory => Path.Combine(_root, "Autosave");
    public string LogsDirectory => Path.Combine(_root, "Logs");
}
