using System.Windows;
using System.Windows.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.ImportExport.Docx;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;
using MERD.Infrastructure.Platform;
using MERD.Infrastructure.Storage;
using MERD.Presentation.Abstractions;
using MERD.Presentation.ViewModels;
using MERD.Wpf.Controls;
using MERD.Wpf.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MERD.Wpf;

public partial class App : System.Windows.Application
{
    private IHost? _host;
    private IErrorHandler? _errors;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var paths = new AppPaths();
        var messages = new WpfMessageService();
        var errors = new ApplicationErrorHandler(paths, messages);
        _errors = errors;
        RegisterGlobalExceptionHandlers();

        try
        {
            _host = Host.CreateDefaultBuilder()
                .ConfigureServices((_, services) =>
                {
                    services.AddSingleton<IClock, SystemClock>();
                    services.AddSingleton<IAppPaths>(paths);
                    services.AddSingleton<IMessageService>(messages);
                    services.AddSingleton<IErrorHandler>(errors);

                    services.AddSingleton<MerdPackageRepository>();
                    services.AddSingleton<IProjectRepository>(provider => provider.GetRequiredService<MerdPackageRepository>());
                    services.AddSingleton<IAutosaveStore, AutosaveStore>();

                    services.AddSingleton<DocumentSession>();
                    services.AddSingleton<DocumentService>();
                    services.AddSingleton<DocumentStructureService>();
                    services.AddSingleton<AssetService>();
                    services.AddSingleton<AutosaveCoordinator>();

                    services.AddSingleton<IDocumentImporter, MarkdownImporter>();
                    services.AddSingleton<IDocumentImporter, DocxImporter>();
                    services.AddSingleton<IDocumentExporter, MarkdownExporter>();
                    services.AddSingleton<IDocumentExporter, PdfExporter>();
                    services.AddSingleton<ImportExportCoordinator>();

                    services.AddSingleton<IFileDialogService, WpfFileDialogService>();
                    services.AddSingleton<IMathRenderer, WpfMathRenderer>();
                    services.AddSingleton<RichDocumentEditor>();
                    services.AddSingleton<PageEditorGateway>();
                    services.AddSingleton<IPageEditorGateway>(provider => provider.GetRequiredService<PageEditorGateway>());

                    services.AddSingleton<MainWindowViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            await _host.StartAsync().ConfigureAwait(true);
            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();
            ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
            await errors.RunAsync("initialize the editor", mainWindow.InitializeAsync).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            errors.Report(exception, "start MERD");
            Shutdown(-1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_host is not null)
            {
                await _host.StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(true);
                _host.Dispose();
            }
        }
        catch (Exception exception)
        {
            _errors?.Report(exception, "shut down MERD", notifyUser: false);
        }
        finally
        {
            base.OnExit(e);
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs eventArgs)
    {
        _errors?.Report(eventArgs.Exception, "process a user-interface action");
        eventArgs.Handled = !IsFatal(eventArgs.Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs eventArgs)
    {
        _errors?.Report(eventArgs.Exception, "complete a background task");
        eventArgs.SetObserved();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs eventArgs)
    {
        if (eventArgs.ExceptionObject is Exception exception)
        {
            _errors?.Report(exception, "process an unrecoverable application action", notifyUser: false);
        }
    }

    private static bool IsFatal(Exception exception)
        => exception is OutOfMemoryException or StackOverflowException or AccessViolationException;
}
