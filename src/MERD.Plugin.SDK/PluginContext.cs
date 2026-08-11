namespace MERD.Plugin.SDK;

/// <summary>
/// Stable, capability-oriented context exposed to new plug-ins. It deliberately
/// contains no Domain, Application or UI implementation types.
/// </summary>
public sealed record PluginContext(
    string PluginId,
    IPluginDocumentHost Documents,
    IPluginEditorHost Editor,
    IPluginAssetHost Assets,
    IPluginSettings Settings,
    IPluginLogger Logger,
    IPluginClock Clock,
    CancellationToken ShutdownToken);

public interface IPluginDocumentHost
{
    Guid? CurrentPageId { get; }
    ValueTask<PluginOperationResult> ExecuteAsync(PluginCommand command, CancellationToken cancellationToken = default);
}

public interface IPluginEditorHost
{
    bool IsPageSelected { get; }
    ValueTask<PluginOperationResult> SendAsync(PluginEditorCommand command, CancellationToken cancellationToken = default);
}

public interface IPluginAssetHost
{
    ValueTask<PluginAssetInfo?> FindAsync(Guid assetId, CancellationToken cancellationToken = default);
    ValueTask<PluginOperationResult<Guid>> ImportAsync(string path, CancellationToken cancellationToken = default);
}

public interface IPluginSettings
{
    ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken = default);
    ValueTask SetAsync(string key, string? value, CancellationToken cancellationToken = default);
}

public interface IPluginLogger
{
    void Debug(string message);
    void Info(string message);
    void Warn(string message);
    void LogError(Exception exception, string message);
}

public interface IPluginClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed record PluginCommand(string Name, IReadOnlyDictionary<string, string?> Arguments);

public sealed record PluginEditorCommand(string Name, IReadOnlyDictionary<string, string?> Arguments);

public sealed record PluginAssetInfo(Guid Id, string FileName, string MediaType, long Length, string Sha256);

public readonly record struct PluginOperationResult(bool Succeeded, string? Error)
{
    public static PluginOperationResult Success() => new(true, null);
    public static PluginOperationResult Failure(string error) => new(false, error);

    public static PluginOperationResult<T> Success<T>(T value) => new(true, value, null);
    public static PluginOperationResult<T> Failure<T>(string error) => new(false, default, error);
}

public readonly record struct PluginOperationResult<T>(bool Succeeded, T? Value, string? Error);
