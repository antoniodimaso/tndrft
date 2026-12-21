using System.Reflection;

namespace tndrft.Avalonia.Services;





internal static class DiagnosticLogPaths
{
    private const string UnknownVersion = "unknown";

    public static string ApplicationVersion { get; } = ResolveApplicationVersion();

    public static string GetVersionDirectory(string baseLogsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseLogsDirectory);
        return Path.Combine(baseLogsDirectory, ApplicationVersion);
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
