using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Services;

internal static class PluginBoundaryExceptionPolicy
{
    public static bool IsIsolatedFailure(Exception exception)
        => !ExceptionPolicy.IsFatal(exception);
}
