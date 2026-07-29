using System.Windows;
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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            _host = Host.CreateDefaultBuilder()
                .ConfigureServices((_, services) =>
                {
                    services.AddSingleton<IClock, SystemClock>();
                    services.AddSingleton<IAppPaths, AppPaths>();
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
                    services.AddSingleton<IMessageService, WpfMessageService>();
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
            await mainWindow.InitializeAsync().ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "MERD — errore di avvio", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(true);
            _host.Dispose();
        }
        base.OnExit(e);
    }
}
