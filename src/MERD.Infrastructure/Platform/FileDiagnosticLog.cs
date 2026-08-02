using System.Globalization;
using System.Text;
using MERD.Application.Abstractions;

namespace MERD.Infrastructure.Platform;

public sealed class FileDiagnosticLog(IAppPaths paths, string applicationVersion) : IDiagnosticLog
{
    private static readonly object WriteGate = new();
    private static DateOnly _lastCleanupDate;
    public string LogsDirectory { get; } = Path.Combine(paths.LogsDirectory, applicationVersion);

    public void Write(Exception exception, string operation)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var entry = new StringBuilder()
                .AppendLine(new string('-', 80))
                .AppendLine("Time (UTC): " + now.ToString("O", CultureInfo.InvariantCulture))
                .AppendLine("MERD version: " + applicationVersion)
                .AppendLine("OS: " + Environment.OSVersion)
                .AppendLine("Runtime: " + Environment.Version)
                .AppendLine("Operation: " + operation)
                .AppendLine(exception.ToString())
                .ToString();
            lock (WriteGate)
            {
                Directory.CreateDirectory(LogsDirectory);
                CleanupOldLogs(now);
                var path = Path.Combine(LogsDirectory, $"merd-{now:yyyyMMdd}.log");
                File.AppendAllText(path, entry, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never replace the original failure.
        }
    }

    private void CleanupOldLogs(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (_lastCleanupDate == today)
        {
            return;
        }
        _lastCleanupDate = today;
        var cutoff = now.UtcDateTime.AddDays(-30);
        foreach (var file in Directory.EnumerateFiles(LogsDirectory, "merd-*.log", SearchOption.TopDirectoryOnly))
        {
            if (File.GetLastWriteTimeUtc(file) < cutoff)
            {
                File.Delete(file);
            }
        }
    }
}
