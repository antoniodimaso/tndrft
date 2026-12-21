using System.Runtime.ExceptionServices;

namespace tndrft.Plugin.Lectern;

internal static class TemporaryArtifactCleanup
{
    public static void RunAfterSetupFailure(Exception operationFailure, Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(operationFailure);
        ArgumentNullException.ThrowIfNull(cleanup);

        try
        {
            cleanup();
        }
        catch (Exception cleanupFailure) when (IsOperationalFailure(cleanupFailure))
        {
            throw new AggregateException(
                "Lectern setup failed and its temporary assets could not be removed.",
                operationFailure,
                cleanupFailure);
        }

        ExceptionDispatchInfo.Capture(operationFailure).Throw();
    }

    public static void RunDuringDispose(Action cleanup, Action<Exception> report)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        ArgumentNullException.ThrowIfNull(report);

        try
        {
            cleanup();
        }
        catch (Exception cleanupFailure) when (IsOperationalFailure(cleanupFailure))
        {
            report(cleanupFailure);
        }
    }

    private static bool IsOperationalFailure(Exception exception)
        => exception is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
