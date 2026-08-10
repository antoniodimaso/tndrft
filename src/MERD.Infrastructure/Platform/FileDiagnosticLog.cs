using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using MERD.Application.Abstractions;

namespace MERD.Infrastructure.Platform;

public sealed partial class FileDiagnosticLog : IDiagnosticLog
{
    private const long MaximumFileBytes = 5L * 1024L * 1024L;
    private const long MaximumDirectoryBytes = 25L * 1024L * 1024L;
    private const int MaximumOperationCharacters = 2 * 1024;
    private const int MaximumMessageCharacters = 16 * 1024;
    private const int MaximumStackCharacters = 128 * 1024;
    private const int MaximumInnerExceptionCharacters = 64 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly object _writeGate = new();
    private readonly string _applicationVersion;
    private readonly IClock _clock;
    private DateOnly _lastAgeCleanupDate;

    public FileDiagnosticLog(IAppPaths paths, string applicationVersion, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);
        _applicationVersion = applicationVersion;
        _clock = clock ?? new SystemClock();
        LogsDirectory = Path.Combine(paths.LogsDirectory, applicationVersion);
    }

    public string LogsDirectory { get; }

    public void Write(Exception exception, string operation)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(exception);
            var now = _clock.UtcNow;
            var entry = JsonSerializer.Serialize(new DiagnosticEntry(
                Guid.NewGuid(),
                now,
                _applicationVersion,
                Environment.OSVersion.ToString(),
                Environment.Version.ToString(),
                Truncate(Redact(operation), MaximumOperationCharacters) ?? string.Empty,
                exception.GetType().FullName ?? exception.GetType().Name,
                Truncate(Redact(exception.Message), MaximumMessageCharacters) ?? string.Empty,
                Truncate(Redact(exception.StackTrace), MaximumStackCharacters),
                Truncate(Redact(exception.InnerException?.ToString()), MaximumInnerExceptionCharacters)), Json)
                + Environment.NewLine;

            lock (_writeGate)
            {
                Directory.CreateDirectory(LogsDirectory);
                CleanupExpired(now);
                var path = ResolveWritablePath(now, Encoding.UTF8.GetByteCount(entry));
                File.AppendAllText(path, entry, Encoding.UTF8);
                EnforceDirectoryLimit(path);
            }
        }
        catch
        {
            // Logging must never replace the original failure.
        }
    }

    private string ResolveWritablePath(DateTimeOffset now, int entryBytes)
    {
        var prefix = $"merd-{now:yyyyMMdd}";
        for (var index = 0; index < 1_000; index++)
        {
            var suffix = index == 0 ? string.Empty : $"-{index:D2}";
            var path = Path.Combine(LogsDirectory, $"{prefix}{suffix}.jsonl");
            if (!File.Exists(path) || new FileInfo(path).Length <= MaximumFileBytes - entryBytes)
            {
                return path;
            }
        }
        throw new IOException("The diagnostic log rotation limit was reached.");
    }

    private void CleanupExpired(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (_lastAgeCleanupDate == today) return;
        _lastAgeCleanupDate = today;

        var cutoff = now.UtcDateTime.AddDays(-30);
        foreach (var file in EnumerateLogs())
        {
            if (file.LastWriteTimeUtc < cutoff) file.Delete();
        }
    }

    private void EnforceDirectoryLimit(string activePath)
    {
        var files = EnumerateLogs()
            .OrderBy(file => file.LastWriteTimeUtc)
            .ThenBy(file => file.Name, StringComparer.Ordinal)
            .ToList();
        var total = files.Sum(file => file.Length);
        foreach (var file in files)
        {
            if (total <= MaximumDirectoryBytes) break;
            if (string.Equals(file.FullName, activePath, PathComparison)) continue;
            total -= file.Length;
            file.Delete();
        }
    }

    private IEnumerable<FileInfo> EnumerateLogs()
        => Directory.EnumerateFiles(LogsDirectory, "merd-*.jsonl", SearchOption.TopDirectoryOnly)
            .Select(path => new FileInfo(path));

    private static string? Redact(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var result = value;
        var temporary = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.IsNullOrWhiteSpace(temporary))
        {
            result = result.Replace(temporary, "<temporary>", PathComparison);
        }
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            result = result.Replace(profile, "<user-profile>", PathComparison);
        }
        result = WindowsPath().Replace(result, "<path>");
        result = UnixPath().Replace(result, "<path>");
        return result;
    }

    [GeneratedRegex("(?<![A-Za-z0-9_])(?:[A-Za-z]:[\\\\/]|\\\\\\\\)[^\\r\\n\\\"']+", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPath();

    [GeneratedRegex("(?<![A-Za-z0-9_])/(?:[^\\r\\n\\t ]+/)+[^\\r\\n\\t ]*", RegexOptions.CultureInvariant)]
    private static partial Regex UnixPath();

    private static string? Truncate(string? value, int maximumCharacters)
        => value is { Length: > 0 } && value.Length > maximumCharacters
            ? string.Concat(value.AsSpan(0, maximumCharacters), "\n<truncated>")
            : value;

    private static StringComparison PathComparison
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private sealed record DiagnosticEntry(
        Guid EventId,
        DateTimeOffset TimestampUtc,
        string ApplicationVersion,
        string OperatingSystem,
        string Runtime,
        string Operation,
        string ExceptionType,
        string Message,
        string? StackTrace,
        string? InnerException);
}
