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
        var documentComposition = DocumentCompositionFactory.Create(paths, errors, clock, dispatcher, plugins);
        var session = documentComposition.Session;
        var documentOperations = documentComposition.Operations;
        var recovery = documentComposition.Recovery;
        var documents = documentComposition.Documents;
        var structure = documentComposition.Structure;
        var assets = documentComposition.Assets;
        IMerdEditorHost? editorHost = null;
        var editorComposition = EditorUiCompositionFactory.Create(
            paths, clock, errors, plugins, session, assets);
        var mapper = editorComposition.Mapper;
        var editor = editorComposition.Editor;
        var stateCoordinator = editorComposition.StateCoordinator;
        var navigator = editorComposition.Navigator;
        var toolPanels = editorComposition.ToolPanels;
        var webAssets = editorComposition.WebAssets;

        var applicationVersion = typeof(App).Assembly.GetName().Version ?? new Version(0, 4, 0);
        var pluginComposition = PluginRuntimeCompositionFactory.Create(
            paths,
            clock,
            errors,
            diagnosticLog,
            documentComposition,
            editorComposition,
            dialogs,
            dialogs,
            () => editorHost ?? throw new InvalidOperationException("The editor host is not ready."));
        var catalog = await pluginComposition.Runtime.LoadAsync(
                [
                    new MerdPluginSource(Path.Combine(AppContext.BaseDirectory, "plugins"), MerdPluginOrigin.Native),
                    new MerdPluginSource(paths.PluginsDirectory, MerdPluginOrigin.External, CreateIfMissing: true)
                ],
                applicationVersion,
                plugins,
                 pluginComposition.HostAdapters,
                 pluginComposition.Settings,
                 (exception, operation) => errors.Report(exception, operation, notifyUser: false),
                 pluginComposition.ContextFactory.Create)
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
        var closePipeline = new DocumentClosePipeline(
            session, stateCoordinator, dialogs, recovery);
        var documentWorkflow = new MainWindowDocumentWorkflow(
            session,
            documents,
            conversion,
            dialogs,
            dialogs,
            stateCoordinator,
            closePipeline,
            navigator,
            fileDrops);
        var editorBinding = new MainWindowEditorBinding(session, editor, errors, navigator);
        var viewModel = new MainWindowViewModel(
            session,
            documentWorkflow,
            editorBinding,
            errors);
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
            pluginComposition.Runtime,
            documentOperations);
        var window = new MainWindow(dependencies);
        windows.Attach(window);
        return window;
    }

    private static void WritePluginDiagnostics(MerdPluginRegistry plugins, ApplicationErrorHandler errors)
    {
        try
        {
            Directory.CreateDirectory(errors.LogsDirectory);
            File.WriteAllText(Path.Combine(errors.LogsDirectory, "plugins.txt"), plugins.CreateDiagnosticSnapshot());
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            errors.Report(exception, "write plug-in diagnostics", notifyUser: false);
        }
    }
}
