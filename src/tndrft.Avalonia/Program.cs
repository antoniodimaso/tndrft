using Avalonia;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Services;
using tndrft.Avalonia.Composition;
using tndrft.Infrastructure.Platform;

namespace tndrft.Avalonia;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var fatalErrors = new FatalExceptionReporter(
            new FileDiagnosticLog(
                new AppPaths(DesktopProduct.Identity.StorageNamespace),
                DiagnosticLogPaths.ApplicationVersion));
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs)
            => fatalErrors.Write("unhandled application-domain exception", NormalizeException(eventArgs.ExceptionObject));
        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            fatalErrors.Write("unobserved task exception", eventArgs.Exception);
            eventArgs.SetObserved();
        };

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            fatalErrors.Write("desktop application terminated unexpectedly", exception);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static Exception NormalizeException(object? error)
        => error as Exception
            ?? new InvalidOperationException(error?.ToString() ?? "No exception object was supplied.");
}

internal sealed class FatalExceptionReporter(IDiagnosticLog diagnosticLog)
{
    private readonly Lock _gate = new();
    private readonly HashSet<Exception> _reported = new(ReferenceEqualityComparer.Instance);

    public void Write(string operation, Exception exception)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(exception);

        lock (_gate)
        {
            if (_reported.Contains(exception))
            {
                return;
            }

            diagnosticLog.Write(exception, operation);
            _reported.Add(exception);
        }
    }
}
