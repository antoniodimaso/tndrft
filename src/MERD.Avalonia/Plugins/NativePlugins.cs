using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Services;
using MERD.Avalonia.Views;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.ImportExport.Docx;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;
using MERD.Presentation.ViewModels;

namespace MERD.Avalonia.Plugins;

internal static class NativePlugins
{
    public static IReadOnlyList<IMerdPlugin> Create()
        =>
        [
            new NativeNavigationPlugin(),
            new NativeDictionaryPlugin(),
            new NativeMediaPlugin(),
            new NativeMathPlugin(),
            new NativeCodePlugin(),
            new NativeLecternPlugin(),
            new NativeImportExportPlugin()
        ];

    private static MerdPluginMetadata Metadata(string id, string name, string description)
        => new(id, name, MerdPluginMetadata.NativeAuthor, new Version(0, 4, 0), description);

    private sealed class NativeNavigationPlugin : IMerdPlugin
    {
        public MerdPluginMetadata Metadata { get; } = NativePlugins.Metadata(
            "antoniodim.merd.navigation",
            "Navigation",
            "Document structure navigation.");

        public void Register(IMerdPluginRegistry registry)
        {
            registry.AddPanel(new MerdPanelContribution(
                "navigator",
                "Navigation",
                MerdPanelPlacement.Left,
                260,
                services => new DocumentNavigatorView(
                    services.GetRequiredService<MainWindowViewModel>(),
                    services.GetRequiredService<IErrorHandler>()),
                100));
        }
    }

    private sealed class NativeDictionaryPlugin : IMerdPlugin
    {
        private const string CommandId = "antoniodim.merd.dictionary.insert";

        public MerdPluginMetadata Metadata { get; } = NativePlugins.Metadata(
            "antoniodim.merd.dictionary",
            "Dictionary",
            "Document dictionary and definition references.");

        public void Register(IMerdPluginRegistry registry)
        {
            registry.AddCommand(new MerdCommandContribution(
                CommandId,
                "Dictionary Entry",
                (services, _) => new ValueTask(services.GetRequiredService<MainWindowViewModel>()
                    .InsertDefinitionCommand.ExecuteAsync(null)),
                services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected,
                100));
            registry.AddMenuItem(new MerdMenuItemContribution(
                "antoniodim.merd.dictionary.menu.insert",
                MerdMenuSlots.Insert,
                "_Dictionary Entry…",
                CommandId,
                100,
                "Ctrl+Alt+D"));
            registry.AddToolbarItem(new MerdToolbarItemContribution(
                "antoniodim.merd.dictionary.toolbar.insert",
                MerdToolbarGroups.Insert,
                CommandId,
                "Insert dictionary entry",
                100,
                "avares://MERD/Assets/Icons/dictionary.png"));
            registry.AddPanel(new MerdPanelContribution(
                "dictionary",
                "Dictionary",
                MerdPanelPlacement.Right,
                320,
                services => new DictionaryView(services.GetRequiredService<MainWindowViewModel>()),
                200));
            registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "antoniodim.merd.dictionary.definition",
                "definition",
                1,
                "definitionBlock",
                ProjectNativeBlock: NativeContentAdapters.ProjectDefinition,
                MaterializeNativeBlock: NativeContentAdapters.MaterializeDefinition));
        }
    }

    private sealed class NativeMediaPlugin : IMerdPlugin
    {
        private const string ImageCommandId = "antoniodim.merd.media.image.insert";
        private const string CanvasCommandId = "antoniodim.merd.media.canvas.insert";

        public MerdPluginMetadata Metadata { get; } = NativePlugins.Metadata(
            "antoniodim.merd.media",
            "Media",
            "Images and drawing canvas.");

        public void Register(IMerdPluginRegistry registry)
        {
            registry.AddCommand(new MerdCommandContribution(
                ImageCommandId,
                "Image",
                (services, _) => new ValueTask(services.GetRequiredService<MainWindowViewModel>()
                    .InsertImageCommand.ExecuteAsync(null)),
                services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected,
                200));
            registry.AddCommand(new MerdCommandContribution(
                CanvasCommandId,
                "Canvas",
                (services, _) =>
                {
                    services.GetRequiredService<MainWindowViewModel>().InsertDrawingCommand.Execute(null);
                    return ValueTask.CompletedTask;
                },
                services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected,
                300));
            registry.AddMenuItem(new MerdMenuItemContribution(
                "antoniodim.merd.media.menu.image",
                MerdMenuSlots.Insert,
                "_Image…",
                ImageCommandId,
                200));
            registry.AddMenuItem(new MerdMenuItemContribution(
                "antoniodim.merd.media.menu.canvas",
                MerdMenuSlots.Insert,
                "_Canvas",
                CanvasCommandId,
                300));
            registry.AddToolbarItem(new MerdToolbarItemContribution(
                "antoniodim.merd.media.toolbar.image",
                MerdToolbarGroups.Insert,
                ImageCommandId,
                "Insert image",
                200,
                "avares://MERD/Assets/Icons/insert-image.png"));
            registry.AddToolbarItem(new MerdToolbarItemContribution(
                "antoniodim.merd.media.toolbar.canvas",
                MerdToolbarGroups.Insert,
                CanvasCommandId,
                "Insert canvas",
                300,
                "avares://MERD/Assets/Icons/canvas.png"));
            registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "antoniodim.merd.media.image",
                "image",
                1,
                "merdImage"));
            registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "antoniodim.merd.media.canvas",
                "canvas",
                1,
                "drawingBlock",
                ProjectNativeBlock: NativeContentAdapters.ProjectCanvas,
                MaterializeNativeBlock: NativeContentAdapters.MaterializeCanvas));
        }
    }

    private sealed class NativeMathPlugin : IMerdPlugin
    {
        private const string FormulaCommandId = "antoniodim.merd.math.formula.insert";
        private const string InlineCommandId = "antoniodim.merd.math.inline.insert";

        public MerdPluginMetadata Metadata { get; } = NativePlugins.Metadata(
            "antoniodim.merd.math",
            "Math",
            "Block and inline mathematical notation.");

        public void Register(IMerdPluginRegistry registry)
        {
            registry.AddCommand(new MerdCommandContribution(
                FormulaCommandId,
                "Math Formula",
                (services, _) => new ValueTask(services.GetRequiredService<MainWindowViewModel>()
                    .InsertMathCommand.ExecuteAsync(null)),
                services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected,
                400));
            registry.AddCommand(new MerdCommandContribution(
                InlineCommandId,
                "Inline Math",
                (services, _) => new ValueTask(services.GetRequiredService<MainWindowViewModel>()
                    .InsertInlineMathCommand.ExecuteAsync(null)),
                services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected,
                500));
            registry.AddMenuItem(new MerdMenuItemContribution(
                "antoniodim.merd.math.menu.formula",
                MerdMenuSlots.Insert,
                "_Math Formula…",
                FormulaCommandId,
                400));
            registry.AddMenuItem(new MerdMenuItemContribution(
                "antoniodim.merd.math.menu.inline",
                MerdMenuSlots.Insert,
                "Math _Inline…",
                InlineCommandId,
                500));
            registry.AddToolbarItem(new MerdToolbarItemContribution(
                "antoniodim.merd.math.toolbar.formula",
                MerdToolbarGroups.Insert,
                FormulaCommandId,
                "Insert math formula",
                400,
                "avares://MERD/Assets/Icons/math-formula.png"));
            registry.AddToolbarItem(new MerdToolbarItemContribution(
                "antoniodim.merd.math.toolbar.inline",
                MerdToolbarGroups.Insert,
                InlineCommandId,
                "Insert inline math",
                500,
                "avares://MERD/Assets/Icons/math-function.png"));
            registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "antoniodim.merd.math.formula",
                "formula",
                1,
                "mathBlock",
                ProjectNativeBlock: NativeContentAdapters.ProjectMath,
                MaterializeNativeBlock: NativeContentAdapters.MaterializeMath));
            registry.AddInlineContent(new MerdInlineContentContribution(
                "antoniodim.merd.math.inline",
                "formula",
                1,
                "inlineMath",
                ProjectNativeContent: NativeContentAdapters.ProjectInlineMath,
                MaterializeNativeContent: NativeContentAdapters.MaterializeInlineMath));
        }
    }

    private sealed class NativeCodePlugin : IMerdPlugin
    {
        private const string CommandId = "antoniodim.merd.code.insert";

        public MerdPluginMetadata Metadata { get; } = NativePlugins.Metadata(
            "antoniodim.merd.code",
            "Code Block",
            "Formatted source code blocks.");

        public void Register(IMerdPluginRegistry registry)
        {
            registry.AddCommand(new MerdCommandContribution(
                CommandId,
                "Code Block",
                (services, _) =>
                {
                    services.GetRequiredService<MainWindowViewModel>().EditorCommand.Execute("insertCodeBlock");
                    return ValueTask.CompletedTask;
                },
                services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected,
                600));
            registry.AddMenuItem(new MerdMenuItemContribution(
                "antoniodim.merd.code.menu.insert",
                MerdMenuSlots.Insert,
                "Code _Block",
                CommandId,
                600,
                "Ctrl+Alt+C"));
            registry.AddToolbarItem(new MerdToolbarItemContribution(
                "antoniodim.merd.code.toolbar.insert",
                MerdToolbarGroups.Insert,
                CommandId,
                "Insert code block",
                600,
                Text: "</>"));
            registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                "antoniodim.merd.code.block",
                "code",
                1,
                "codeBlock",
                ProjectNativeBlock: NativeContentAdapters.ProjectCode,
                MaterializeNativeBlock: NativeContentAdapters.MaterializeCode));
        }
    }

    private sealed class NativeLecternPlugin : IMerdPlugin
    {
        public MerdPluginMetadata Metadata { get; } = NativePlugins.Metadata(
            "antoniodim.merd.lectern",
            "Lectern",
            "Integrated PDF reading panel.");

        public void Register(IMerdPluginRegistry registry)
        {
            registry.AddPanel(new MerdPanelContribution(
                "lectern",
                "Lectern",
                MerdPanelPlacement.Right,
                620,
                services => services.GetRequiredService<LecternView>(),
                300));
        }
    }

    private sealed class NativeImportExportPlugin : IMerdPlugin
    {
        public MerdPluginMetadata Metadata { get; } = NativePlugins.Metadata(
            "antoniodim.merd.formats",
            "Document Formats",
            "Native import and export formats.");

        public void Register(IMerdPluginRegistry registry)
        {
            registry.AddImporter(new MerdImporterContribution(
                "antoniodim.merd.formats.markdown.import",
                "Markdown",
                _ => new MarkdownImporter(),
                100));
            registry.AddImporter(new MerdImporterContribution(
                "antoniodim.merd.formats.docx.import",
                "Word document",
                _ => new DocxImporter(),
                200));
            registry.AddExporter(new MerdExporterContribution(
                "antoniodim.merd.formats.markdown.export",
                "Markdown",
                ".md",
                _ => new MarkdownExporter(),
                100));
            registry.AddExporter(new MerdExporterContribution(
                "antoniodim.merd.formats.pdf.export",
                "PDF",
                ".pdf",
                _ => new PdfExporter(),
                200));
        }
    }
}
