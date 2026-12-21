using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Composition;
using tndrft.Avalonia.Services;
using tndrft.Infrastructure.Platform;

namespace tndrft.Avalonia;

public sealed partial class App : global::Avalonia.Application
{
    private static ProductIdentity Identity => DesktopProduct.Identity;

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
            ShowMainWindow(desktop, bootstrap, mainWindow);
        }
        catch (ThemeRecoveryRequiredException exception)
        {
            ShowThemeRecovery(desktop, bootstrap, exception);
        }
        catch (Exception exception) when (CanShowStartupFailure(exception))
        {
            var message = ReportStartupFailure(
                exception,
                new FileDiagnosticLog(
                    new AppPaths(Identity.StorageNamespace),
                    DiagnosticLogPaths.ApplicationVersion),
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

    private static void ShowMainWindow(
        IClassicDesktopStyleApplicationLifetime desktop, Window bootstrap, Window mainWindow)
    {
        desktop.MainWindow = mainWindow;
        mainWindow.Show();
        bootstrap.Close();
        desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
    }

    private static void ShowThemeRecovery(
        IClassicDesktopStyleApplicationLifetime desktop,
        Window bootstrap,
        ThemeRecoveryRequiredException failure)
    {
        desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
        bootstrap.Width = 450;
        bootstrap.Height = 175;
        var useClassic = new Button { Content = "Use Classic", MinWidth = 100 };
        var cancel = new Button { Content = "Cancel", MinWidth = 80 };
        bootstrap.Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = $"The active color theme '{failure.ThemeId}' is unavailable or damaged. Its file will be preserved. Choose Classic to continue, or cancel startup.",
                    TextWrapping = global::Avalonia.Media.TextWrapping.Wrap
                },
                new StackPanel
                {
                    Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 7,
                    Children = { useClassic, cancel }
                }
            }
        };
        cancel.Click += (_, _) => bootstrap.Close();
        useClassic.Click += async (_, _) =>
        {
            useClassic.IsEnabled = false;
            try
            {
                var paths = new AppPaths(Identity.StorageNamespace);
                var theme = new UiThemeService(paths);
                await theme.RecoverToClassicAsync();
                var mainWindow = await DesktopComposition.CreateMainWindowAsync(Identity);
                ShowMainWindow(desktop, bootstrap, mainWindow);
            }
            catch (Exception exception) when (CanShowStartupFailure(exception))
            {
                bootstrap.Content = new TextBlock
                {
                    Margin = new Thickness(24),
                    Text = ReportStartupFailure(exception,
                        new FileDiagnosticLog(new AppPaths(Identity.StorageNamespace), DiagnosticLogPaths.ApplicationVersion),
                        Identity),
                    TextWrapping = global::Avalonia.Media.TextWrapping.Wrap
                };
                desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
            }
        };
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
