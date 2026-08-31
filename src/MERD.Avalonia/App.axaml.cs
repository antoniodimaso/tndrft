using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using MERD.Application.Abstractions;
using MERD.Avalonia.Composition;
using MERD.Avalonia.Services;
using MERD.Infrastructure.Platform;

namespace MERD.Avalonia;

public sealed partial class App : global::Avalonia.Application
{
    private static readonly ProductIdentity Identity = new(
        "MERD",
        "MERD documents",
        "MERD Core",
        "MERD");

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var bootstrap = CreateBootstrapWindow(Identity);
            desktop.MainWindow = bootstrap;
            CompleteInitializationAsync(desktop, bootstrap);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static Window CreateBootstrapWindow(ProductIdentity identity)
        => new()
        {
            Title = identity.DisplayName,
            Width = 360,
            Height = 120,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = $"Loading {identity.DisplayName}…", HorizontalAlignment = HorizontalAlignment.Center },
                    new ProgressBar { IsIndeterminate = true, Height = 4 }
                }
            }
        };

    private static async void CompleteInitializationAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        Window bootstrap)
    {
        try
        {
            var mainWindow = await DesktopComposition.CreateMainWindowAsync(Identity);
            desktop.MainWindow = mainWindow;
            mainWindow.Show();
            bootstrap.Close();
            desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
        }
        catch (Exception exception) when (CanShowStartupFailure(exception))
        {
            var message = ReportStartupFailure(
                exception,
                new FileDiagnosticLog(new AppPaths(), DiagnosticLogPaths.ApplicationVersion),
                Identity);
            bootstrap.Content = new TextBlock
            {
                Margin = new Thickness(24),
                Text = message,
                TextWrapping = global::Avalonia.Media.TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
        }
    }

    internal static bool CanShowStartupFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return ExceptionPolicy.IsOperational(exception)
            || exception is ThemeContractException or ThemeValidationException;
    }

    internal static string ReportStartupFailure(
        Exception exception,
        IDiagnosticLog diagnosticLog,
        ProductIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(diagnosticLog);
        ArgumentNullException.ThrowIfNull(identity);

        try
        {
            diagnosticLog.Write(exception, "initialize desktop application");
            return $"{identity.DisplayName} could not start. See the diagnostic log.";
        }
        catch (Exception diagnosticException) when (ExceptionPolicy.IsOperational(diagnosticException))
        {
            return $"{identity.DisplayName} could not start. The diagnostic log could not be written.";
        }
    }
}
