namespace MERD.Application.Results;

public readonly record struct OperationResult(bool Succeeded, string? Error)
{
    public static OperationResult Success() => new(true, null);
    public static OperationResult Failure(string error) => new(false, error);

    public static OperationResult<T> Success<T>(T value) => new(true, value, null);
    public static OperationResult<T> Failure<T>(string error) => new(false, default, error);
}

public readonly record struct OperationResult<T>(bool Succeeded, T? Value, string? Error);
