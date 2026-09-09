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
using MERD.Plugin.UI.Contracts;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace MERD.Avalonia.Composition;

internal sealed record PluginRuntimeComposition(
    PluginLoader Runtime,
    JsonPluginSettingsStore Settings,
    PluginUiContributionCatalog UiContributions,
    PluginCapabilityFactory ContextFactory);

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
        Func<IEditorHost> editorHost)
    {
        var assemblySharing = PluginAssemblySharingPolicy.CreateForSharedAssemblyClosure(
            typeof(IPluginContributionProvider).Assembly,
            typeof(IPluginUiContributionProvider).Assembly,
            typeof(AvaloniaXamlLoader).Assembly,
            typeof(NativeWebView).Assembly);
        var runtime = new PluginLoader(
            assemblySharing,
            Path.Combine(paths.CacheDirectory, "VerifiedPlugins"),
            clock);
        var settings = new JsonPluginSettingsStore(paths);
        var uiContributions = new PluginUiContributionCatalog();
        var contextFactory = new PluginCapabilityFactory(
            documents.Session,
            documents.Structure,
            editor.StateCoordinator,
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
        return new PluginRuntimeComposition(runtime, settings, uiContributions, contextFactory);
    }
}
