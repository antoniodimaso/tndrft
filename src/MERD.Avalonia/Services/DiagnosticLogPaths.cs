using System.Reflection;

namespace MERD.Avalonia.Services;





internal static class DiagnosticLogPaths
{
    private const string UnknownVersion = "unknown";

    public static string ApplicationVersion { get; } = ResolveApplicationVersion();

    public static string GetVersionDirectory(string baseLogsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseLogsDirectory);
        return Path.Combine(baseLogsDirectory, ApplicationVersion);
    }

    public static string GetDefaultVersionDirectory()
    {
        var baseDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MERD",
            "Logs");

        return GetVersionDirectory(baseDirectory);
    }

    private static string ResolveApplicationVersion()
    {
        var version = typeof(DiagnosticLogPaths).Assembly
            .GetName()
            .Version;

        if (version is null)
        {
            return UnknownVersion;
        }

        var value = version.ToString(3);
        return string.IsNullOrWhiteSpace(value) ? UnknownVersion : value;
    }
}
