namespace tndrft.Application.Results;

public enum OperationErrorSeverity
{
    Information,
    Warning,
    Error,
    Fatal
}

public sealed record OperationError(
    string Code,
    string Message,
    string Phase,
    string Component,
    string? PluginId = null,
    Guid? DocumentId = null,
    OperationErrorSeverity Severity = OperationErrorSeverity.Error);

public readonly record struct OperationResult(
    bool Succeeded,
    string? Error,
    OperationError? Details = null)
{
    public static OperationResult Success() => new(true, null);
    public static OperationResult Failure(string error, OperationError? details = null)
        => new(false, error, details);

    public static OperationResult<T> Success<T>(T value) => new(true, value, null);
    public static OperationResult<T> Failure<T>(string error, OperationError? details = null)
        => new(false, default, error, details);
}

public readonly record struct OperationResult<T>(
    bool Succeeded,
    T? Value,
    string? Error,
    OperationError? Details = null);
