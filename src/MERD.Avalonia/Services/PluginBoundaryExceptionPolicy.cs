using MERD.Application.Abstractions;

namespace MERD.Avalonia.Services;

internal static class PluginBoundaryExceptionPolicy
{
    public static bool IsIsolatedFailure(Exception exception)
        => !ExceptionPolicy.IsFatal(exception);
}
