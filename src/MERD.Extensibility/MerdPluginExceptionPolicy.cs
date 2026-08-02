namespace MERD.Extensibility;

internal static class MerdPluginExceptionPolicy
{
    public static bool IsRecoverable(Exception exception)
        => exception is not OutOfMemoryException
            and not StackOverflowException
            and not AccessViolationException;
}
