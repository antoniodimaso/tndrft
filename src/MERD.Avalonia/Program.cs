using Avalonia;
using MERD.Avalonia.Services;
using MERD.Infrastructure.Platform;

namespace MERD.Avalonia;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs)
            => WriteFatalLog("Unhandled AppDomain exception", eventArgs.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            WriteFatalLog("Unobserved task exception", eventArgs.Exception);
            eventArgs.SetObserved();
        };

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            WriteFatalLog("MERD terminated unexpectedly", exception);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static void WriteFatalLog(string context, object? error)
    {
        try
        {
            var exception = error as Exception
                ?? new InvalidOperationException(error?.ToString() ?? "No exception object was supplied.");
            new FileDiagnosticLog(new AppPaths(), DiagnosticLogPaths.ApplicationVersion)
                .Write(exception, context);
        }
        catch
        {
            // Last-resort logging must never replace the original failure.
        }
    }
}
