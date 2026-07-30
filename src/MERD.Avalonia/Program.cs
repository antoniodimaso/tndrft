using Avalonia;
using MERD.Avalonia.Services;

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
            var directory = DiagnosticLogPaths.GetDefaultVersionDirectory();
            Directory.CreateDirectory(directory);

            var path = Path.Combine(directory, "fatal.log");
            var entry = string.Join(
                Environment.NewLine,
                new string('-', 80),
                DateTimeOffset.Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                $"MERD version: {DiagnosticLogPaths.ApplicationVersion}",
                $"OS: {Environment.OSVersion}",
                $"Runtime: {Environment.Version}",
                context,
                error?.ToString() ?? "No exception object was supplied.",
                string.Empty);

            File.AppendAllText(path, entry);
        }
        catch
        {
            // Last-resort logging must never replace the original failure.
        }
    }
}
