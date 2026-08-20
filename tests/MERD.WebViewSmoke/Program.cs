using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace MERD.WebViewSmoke;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("The real WebView smoke test is supported on Windows only.");
            return 2;
        }

        AppBuilder.Configure<SmokeApplication>()
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args);
        return SmokeApplication.ExitCode;
    }
}

internal sealed class SmokeApplication : Application
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private int _completed;
    private bool _adapterCreated;
    private NativeWebView? _webView;
    private IClassicDesktopStyleApplicationLifetime? _desktop;

    public static int ExitCode { get; private set; } = 1;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            Console.Error.WriteLine("A desktop application lifetime is required.");
            return;
        }

        _desktop = desktop;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _webView = new NativeWebView();
        _webView.AdapterCreated += OnAdapterCreated;
        _webView.NavigationCompleted += OnNavigationCompleted;

        var window = new Window
        {
            Title = "MERD WebView smoke test",
            Width = 640,
            Height = 480,
            ShowInTaskbar = false,
            Content = _webView
        };
        desktop.MainWindow = window;
        window.Show();

        _ = FailOnTimeoutAsync();
        base.OnFrameworkInitializationCompleted();
    }

    private void OnAdapterCreated(object? sender, EventArgs args)
    {
        _adapterCreated = true;
        var editorPath = Path.Combine(AppContext.BaseDirectory, "editor", "index.html");
        _webView!.Navigate(new Uri(editorPath));
    }

    private async void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            Finish("The native WebView failed to load the packaged editor.");
            return;
        }

        try
        {
            await _webView!.InvokeScript(
                "if (!document.documentElement || !document.body) throw new Error('editor DOM unavailable');");
            Finish(null);
        }
        catch (Exception exception)
        {
            Finish($"The native WebView could not execute JavaScript: {exception.Message}");
        }
    }

    private async Task FailOnTimeoutAsync()
    {
        await Task.Delay(Timeout).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() => Finish(_adapterCreated
            ? "The native WebView did not finish loading the editor within 20 seconds."
            : "The native WebView adapter was not created within 20 seconds."));
    }

    private void Finish(string? error)
    {
        if (Interlocked.Exchange(ref _completed, 1) != 0) return;

        if (error is null)
        {
            ExitCode = 0;
            Console.WriteLine("Native WebView loaded the packaged MERD editor and executed JavaScript.");
        }
        else
        {
            Console.Error.WriteLine(error);
        }

        if (_webView is not null)
        {
            _webView.AdapterCreated -= OnAdapterCreated;
            _webView.NavigationCompleted -= OnNavigationCompleted;
        }
        _desktop?.Shutdown();
    }
}
