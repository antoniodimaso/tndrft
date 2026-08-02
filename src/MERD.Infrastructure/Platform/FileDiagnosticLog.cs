using System.Globalization;
using System.Text;
using MERD.Application.Abstractions;

namespace MERD.Infrastructure.Platform;

public sealed class FileDiagnosticLog(IAppPaths paths, string applicationVersion) : IDiagnosticLog
{
    public string LogsDirectory { get; } = Path.Combine(paths.LogsDirectory, applicationVersion);

    public void Write(Exception exception, string operation)
    {
        try
        {
            Directory.CreateDirectory(LogsDirectory);
            var path = Path.Combine(LogsDirectory, $"merd-{DateTimeOffset.Now:yyyyMMdd}.log");
            var entry = new StringBuilder()
                .AppendLine(new string('-', 80))
                .AppendLine("Time: " + DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture))
                .AppendLine("MERD version: " + applicationVersion)
                .AppendLine("OS: " + Environment.OSVersion)
                .AppendLine("Runtime: " + Environment.Version)
                .AppendLine("Operation: " + operation)
                .AppendLine(exception.ToString())
                .ToString();
            File.AppendAllText(path, entry);
        }
        catch
        {
            // Logging must never replace the original failure.
        }
    }
}
