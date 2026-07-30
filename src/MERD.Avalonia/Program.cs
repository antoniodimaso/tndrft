using Avalonia;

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
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MERD", "Logs", "fatal.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(
                path,
                $"{new string('-', 80)}{Environment.NewLine}{DateTimeOffset.Now:O}{Environment.NewLine}{context}{Environment.NewLine}{error}{Environment.NewLine}");
        }
        catch
        {
            // Last-resort logging must never replace the original failure.
        }
    }
}
