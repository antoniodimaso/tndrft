namespace tndrft.Extensibility;

internal static class PluginExceptionPolicy
{
    public static bool IsRecoverable(Exception exception)
        => exception is not OutOfMemoryException
            and not StackOverflowException
            and not AccessViolationException;
}
