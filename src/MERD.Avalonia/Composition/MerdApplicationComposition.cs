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
        var documentComposition = DocumentCompositionFactory.Create(paths, errors, clock, dispatcher, plugins);
        var session = documentComposition.Session;
        var documentOperations = documentComposition.Operations;
        var recovery = documentComposition.Recovery;
        var documents = documentComposition.Documents;
        var structure = documentComposition.Structure;
        var assets = documentComposition.Assets;
        var mapper = new TiptapDocumentMapper(plugins, errors);
        var editor = new NativeWebEditorGateway(errors, mapper);
        var stateCoordinator = new DocumentStateCoordinator();
        stateCoordinator.Register(editor.FlushAsync);
        var navigator = new WorkspaceNavigator(session, editor, stateCoordinator);
        var toolPanels = new MerdToolPanelService();
        IEmbeddedWebAssetProvider webAssets = new EditorAssetLocator(paths, clock, errors);

        var nativePluginUi = new NativePluginUiAdapters(
            session, structure, stateCoordinator, navigator, errors,
            assets, dialogs, webAssets);
        var hostAdapters = new PluginHostAdapters(
            nativePluginUi,
            new NativePluginFormatAdapters(),
            nativePluginUi);

        var applicationVersion = typeof(App).Assembly.GetName().Version ?? new Version(0, 4, 0);
        var settingsStore = new JsonPluginSettingsStore(paths);
        IMerdEditorHost? editorHost = null;
        var pluginContextFactory = new MerdPluginContextFactory(
            session,
            navigator,
            assets,
            editor,
            () => editorHost ?? throw new InvalidOperationException("The editor host is not ready."),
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
                hostAdapters,
                settingsStore,
                (exception, operation) => errors.Report(exception, operation, notifyUser: false),
                pluginContextFactory.Create)
            .ConfigureAwait(true);
        plugins.Seal();

        var importExport = ImportExportCompositionFactory.Create(
            plugins, errors, session, documentOperations, dispatcher);
        var importers = importExport.Importers;
        var exporters = importExport.Exporters;
        var conversion = importExport.Conversion;
        var exportCoordinator = new DesktopExportCoordinator(
            exporters,
            conversion,
            session,
            stateCoordinator,
            dialogs,
            dialogs,
            errors);
        var fileDrops = new MerdFileDropRouter(plugins, errors);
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
        editorHost = viewModel;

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
