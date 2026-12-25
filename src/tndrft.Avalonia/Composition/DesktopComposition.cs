using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Docking;
using tndrft.Avalonia.Services;
using tndrft.Avalonia.Views;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Loading;
using tndrft.Extensibility.Registry;
using tndrft.Extensibility.Services;
using tndrft.Extensibility.Contributions;
using tndrft.ImportExport.Contracts;
using tndrft.Infrastructure.Platform;
using tndrft.ImportExport.Markdown;
using tndrft.ImportExport.PlainText;
using tndrft.Infrastructure.Storage;
using tndrft.Presentation.Abstractions;
using tndrft.Presentation.Services;
using tndrft.Presentation.ViewModels;
using tndrft.UI.Contracts;

namespace tndrft.Avalonia.Composition;

public static class DesktopComposition
{
    public static async Task<MainWindow> CreateMainWindowAsync(ProductIdentity identity)
    {
        var windows = new DesktopWindowContext();
        var paths = new AppPaths(identity.StorageNamespace);
        ArgumentNullException.ThrowIfNull(identity);
        var dialogs = new AvaloniaDialogService(windows, identity);
        var dispatcher = new AvaloniaApplicationDispatcher();
        var clock = new SystemClock();
        var diagnosticLog = new FileDiagnosticLog(paths, DiagnosticLogPaths.ApplicationVersion, clock);
        var errors = new ApplicationErrorHandler(dialogs, diagnosticLog);
        var theme = new UiThemeService(paths);
        await theme.ApplyStoredThemeAsync().ConfigureAwait(true);

        var plugins = new PluginRegistry();
        RegisterBuiltInFormats(plugins);
        var documentComposition = DocumentCompositionFactory.Create(paths, errors, clock, dispatcher, plugins);
        var session = documentComposition.Session;
        var documentOperations = documentComposition.Operations;
        var recovery = documentComposition.Recovery;
        var documents = documentComposition.Documents;
        var structure = documentComposition.Structure;
        var assets = documentComposition.Assets;
        IEditorHost? editorHost = null;
        var editorComposition = EditorUiCompositionFactory.Create(
            paths, clock, errors, plugins, session, assets);
        var mapper = editorComposition.Mapper;
        var editor = editorComposition.Editor;
        var stateCoordinator = editorComposition.StateCoordinator;
        var navigator = editorComposition.Navigator;
        var toolPanels = editorComposition.ToolPanels;
        var webAssets = editorComposition.WebAssets;
        if (OperatingSystem.IsWindows())
        {
            plugins.RegisterCore(core => core.AddExporter(new HostExporterContribution(
                "tndrft.core.export.pdf", "PDF", ".pdf",
                () => new EditorPdfExporter(
                    token => webAssets.GetEditorUriAsync(EditorAssetLocator.DescribePlugins(plugins), token),
                    () => editor.ThemePayload,
                    mapper,
                    dispatcher),
                200)));
        }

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
                    new PluginSource(Path.Combine(AppContext.BaseDirectory, "plugins"), PluginOrigin.Native),
                    new PluginSource(paths.PluginsDirectory, PluginOrigin.External, CreateIfMissing: true)
                ],
                applicationVersion,
                plugins,
                pluginComposition.Settings,
                 (exception, operation) => errors.Report(exception, operation, notifyUser: false),
                 pluginComposition.ContextFactory.Create,
                 pluginComposition.UiContributions,
                 pluginComposition.ContextFactory.Create)
            .ConfigureAwait(true);
        plugins.Seal();
        theme.ConfigurePluginAppearances(plugins, catalog);

        var importExport = ImportExportCompositionFactory.Create(
            plugins, errors, session, documentOperations, dispatcher);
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
        var fileDrops = new PluginFileDropRouter(plugins, errors);
        var closePipeline = new DocumentClosePipeline(
            session, stateCoordinator, dialogs, recovery, documentComposition.PackagePublisher);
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
        var viewModel = new MainWindowViewModel(new MainWindowViewModelDependencies(
            session,
            documentWorkflow,
            editorBinding,
            errors,
            identity));
        editorHost = viewModel;

        await WritePluginDiagnosticsAsync(plugins, errors).ConfigureAwait(true);
        var dependencies = new MainWindowDependencies(
            viewModel,
            identity,
            pluginComposition.UiContributions,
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
            documentOperations,
            new WorkspaceLayoutStore(paths.WorkspaceLayoutPath),
            new ToolbarLayoutStore(paths.ToolbarLayoutPath, clock),
            new WorkspacePageTabsStore(paths.WorkspacePageTabsPath));
        var window = new MainWindow(dependencies);
        windows.Attach(window);
        return window;
    }

    internal static void RegisterBuiltInFormats(PluginRegistry plugins)
    {
        // The format IDs are reserved before plug-in loading, and the factories
        // read projection contributions when composition runs after registration.
        IEnumerable<MarkdownProjection> MarkdownProjections()
            => plugins.MarkdownProjections.Select(item => item.Contribution.Projection);

        plugins.RegisterCore(core =>
        {
            core.AddImporter(new HostImporterContribution(
                "tndrft.core.import.markdown", "Markdown", () => new MarkdownImporter(MarkdownProjections()), 100));
            core.AddImporter(new HostImporterContribution(
                "tndrft.core.import.plaintext", "Plain text", () => new PlainTextImporter(), 110));
            core.AddExporter(new HostExporterContribution(
                "tndrft.core.export.markdown", "Markdown", ".md", () => new MarkdownExporter(MarkdownProjections()), 100));
            core.AddExporter(new HostExporterContribution(
                "tndrft.core.export.plaintext", "Plain text", ".txt", () => new PlainTextExporter(), 110));
        });
    }

    private static async Task WritePluginDiagnosticsAsync(PluginRegistry plugins, ApplicationErrorHandler errors)
    {
        try
        {
            await Task.Run(() => Directory.CreateDirectory(errors.LogsDirectory)).ConfigureAwait(false);
            await File.WriteAllTextAsync(
                Path.Combine(errors.LogsDirectory, "plugins.txt"),
                plugins.CreateDiagnosticSnapshot()).ConfigureAwait(false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            errors.Report(exception, "write plug-in diagnostics", notifyUser: false);
        }
    }
}
