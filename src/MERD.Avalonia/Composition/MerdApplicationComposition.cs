using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.Avalonia.Views;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.Infrastructure.Platform;
using MERD.Infrastructure.Storage;
using MERD.Presentation.Abstractions;
using MERD.Presentation.Services;
using MERD.Presentation.ViewModels;
using MERD.UI.Contracts;

namespace MERD.Avalonia.Composition;

public static class MerdApplicationComposition
{
    public static async Task<MainWindow> CreateMainWindowAsync()
    {
        var windows = new DesktopWindowContext();
        var paths = new AppPaths();
        var dialogs = new AvaloniaDialogService(windows);
        var dispatcher = new AvaloniaApplicationDispatcher();
        var clock = new SystemClock();
        var diagnosticLog = new FileDiagnosticLog(paths, DiagnosticLogPaths.ApplicationVersion, clock);
        var errors = new ApplicationErrorHandler(dialogs, diagnosticLog);
        var theme = new UiThemeService(errors);
        theme.ApplyStoredTheme();

        var plugins = new MerdPluginRegistry();
        var pluginRuntime = new MerdPluginLoader(Path.Combine(paths.CacheDirectory, "VerifiedPlugins"), clock);
        var pluginServices = new MerdHostContext();
        var session = new DocumentSession(clock);
        var documentOperations = new DocumentOperationGate();
        IProjectRepository repository = new PluginAwareProjectRepository(
            new MerdPackageRepository(clock), plugins, errors);
        var recovery = new DocumentRecoveryService(repository, paths, errors, clock);
        var documents = new DocumentService(
            session,
            repository,
            clock,
            errors,
            recovery,
            documentOperations,
            dispatcher);
        var structure = new DocumentStructureService(session);
        var assets = new AssetService(session, new LocalAssetFileReader(), dispatcher);
        var mapper = new TiptapDocumentMapper(plugins, errors);
        var editor = new NativeWebEditorGateway(errors, mapper);
        var stateCoordinator = new DocumentStateCoordinator();
        stateCoordinator.Register(editor.FlushAsync);
        var navigator = new WorkspaceNavigator(session, editor, stateCoordinator);
        var toolPanels = new MerdToolPanelService();
        IEmbeddedWebAssetProvider webAssets = new EditorAssetLocator(paths, clock, errors);

        pluginServices.Add<IErrorHandler>(errors);
        pluginServices.Add<IMessageService>(dialogs);
        pluginServices.Add<IFileDialogService>(dialogs);
        pluginServices.Add<IAppPaths>(paths);
        pluginServices.Add<IApplicationDispatcher>(dispatcher);
        pluginServices.Add<IReadOnlyMerdPluginRegistry>(plugins);
        pluginServices.Add(session);
        pluginServices.Add(documents);
        pluginServices.Add(structure);
        pluginServices.Add(assets);
        pluginServices.Add<IPageEditorGateway>(editor);
        pluginServices.Add<IMerdEditorPluginChannel>(editor);
        pluginServices.Add<IDocumentStateCoordinator>(stateCoordinator);
        pluginServices.Add<IMerdWorkspaceNavigator>(navigator);
        pluginServices.Add<IMerdToolPanelService>(toolPanels);
        pluginServices.Add<IDocumentRecoveryService>(recovery);
        pluginServices.Add(webAssets);
        pluginServices.Add<IMerdPluginFormatAdapterRegistry>(new NativePluginFormatAdapters());
        var nativePluginUi = new NativePluginUiAdapters(
            session, structure, stateCoordinator, navigator, errors,
            assets, dialogs, webAssets);
        pluginServices.Add<IMerdPluginPanelAdapterRegistry>(nativePluginUi);
        pluginServices.Add<IMerdPluginContentAdapterRegistry>(nativePluginUi);

        var applicationVersion = typeof(App).Assembly.GetName().Version ?? new Version(0, 4, 0);
        var settingsStore = new JsonPluginSettingsStore(paths);
        var pluginContextFactory = new MerdPluginContextFactory(
            session,
            navigator,
            assets,
            editor,
            () => pluginServices.GetRequired<IMerdEditorHost>(),
            dialogs,
            dialogs,
            toolPanels,
            settingsStore,
            errors,
            diagnosticLog,
            clock);
        var catalog = await pluginRuntime.LoadAsync(
                [
                    new MerdPluginSource(Path.Combine(AppContext.BaseDirectory, "plugins"), MerdPluginOrigin.Native),
                    new MerdPluginSource(paths.PluginsDirectory, MerdPluginOrigin.External, CreateIfMissing: true)
                ],
                applicationVersion,
                plugins,
                pluginServices,
                settingsStore,
                (exception, operation) => errors.Report(exception, operation, notifyUser: false),
                pluginContextFactory.Create)
            .ConfigureAwait(true);
        plugins.Seal();

        var importers = CreateImporters(plugins, pluginServices, errors);
        var exporters = CreateExporters(plugins, pluginServices, errors);
        var conversion = new ImportExportCoordinator(
            importers,
            exporters.Values,
            session,
            errors,
            documentOperations,
            dispatcher);
        var exportCoordinator = new DesktopExportCoordinator(
            exporters,
            conversion,
            session,
            stateCoordinator,
            dialogs,
            dialogs,
            errors);
        var fileDrops = new MerdFileDropRouter(plugins, pluginServices, errors);
        pluginServices.Add<IMerdFileDropRouter>(fileDrops);
        var viewModel = new MainWindowViewModel(
            session,
            documents,
            conversion,
            dialogs,
            dialogs,
            errors,
            editor,
            stateCoordinator,
            recovery,
            navigator,
            fileDrops);
        pluginServices.Add(viewModel);
        pluginServices.Add<IMerdEditorHost>(viewModel);
        pluginServices.Add<IMerdPluginCatalog>(catalog);
        pluginServices.Seal();

        WritePluginDiagnostics(plugins, errors);
        var dependencies = new MainWindowDependencies(
            viewModel,
            theme,
            dialogs,
            errors,
            editor,
            webAssets,
            session,
            plugins,
            pluginServices,
            catalog,
            exportCoordinator,
            stateCoordinator,
            navigator,
            recovery,
            toolPanels,
            pluginRuntime,
            documentOperations);
        var window = new MainWindow(dependencies);
        windows.Attach(window);
        return window;
    }

    private static IReadOnlyList<IDocumentImporter> CreateImporters(
        IReadOnlyMerdPluginRegistry plugins,
        MerdHostContext services,
        IErrorHandler errors)
    {
        var result = new List<IDocumentImporter>();
        foreach (var registered in plugins.Importers)
        {
            try { result.Add(registered.Contribution.CreateImporter(services)); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                errors.Report(exception, $"initialize importer '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
        return result;
    }

    private static IReadOnlyDictionary<string, IDocumentExporter> CreateExporters(
        IReadOnlyMerdPluginRegistry plugins,
        MerdHostContext services,
        IErrorHandler errors)
    {
        var result = new Dictionary<string, IDocumentExporter>(StringComparer.Ordinal);
        foreach (var registered in plugins.Exporters)
        {
            try { result.Add(registered.Contribution.Id, registered.Contribution.CreateExporter(services)); }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                errors.Report(exception, $"initialize exporter '{registered.Contribution.Id}'", notifyUser: false);
            }
        }
        return result;
    }

    private static void WritePluginDiagnostics(IReadOnlyMerdPluginRegistry plugins, IErrorHandler errors)
    {
        try
        {
            Directory.CreateDirectory(errors.LogsDirectory);
            File.WriteAllText(Path.Combine(errors.LogsDirectory, "plugins.txt"), plugins.CreateDiagnosticSnapshot());
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors.Report(exception, "write plug-in diagnostics", notifyUser: false);
        }
    }
}
