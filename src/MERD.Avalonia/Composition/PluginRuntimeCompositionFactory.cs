using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.Infrastructure.Platform;
using MERD.Plugin.SDK;
using MERD.Presentation.Abstractions;
using MERD.Presentation.Services;
using MERD.UI.Contracts;

namespace MERD.Avalonia.Composition;

internal sealed record PluginRuntimeComposition(
    MerdPluginLoader Runtime,
    JsonPluginSettingsStore Settings,
    PluginHostAdapters HostAdapters,
    MerdPluginContextFactory ContextFactory);

internal static class PluginRuntimeCompositionFactory
{
    public static PluginRuntimeComposition Create(
        AppPaths paths,
        IClock clock,
        IErrorHandler errors,
        IDiagnosticLog diagnosticLog,
        DocumentComposition documents,
        EditorUiComposition editor,
        IMessageService messages,
        IFileDialogService files,
        Func<IMerdEditorHost> editorHost)
    {
        var runtime = new MerdPluginLoader(Path.Combine(paths.CacheDirectory, "VerifiedPlugins"), clock);
        var settings = new JsonPluginSettingsStore(paths);
        var nativePluginUi = new NativePluginUiAdapters(
            documents.Session,
            documents.Structure,
            editor.StateCoordinator,
            editor.Navigator,
            errors,
            documents.Assets,
            files,
            editor.WebAssets);
        var hostAdapters = new PluginHostAdapters(
            nativePluginUi,
            new NativePluginFormatAdapters(),
            nativePluginUi);
        var contextFactory = new MerdPluginContextFactory(
            documents.Session,
            editor.Navigator,
            documents.Assets,
            editor.Editor,
            editorHost,
            messages,
            files,
            editor.ToolPanels,
            settings,
            errors,
            diagnosticLog,
            clock);
        return new PluginRuntimeComposition(runtime, settings, hostAdapters, contextFactory);
    }
}
