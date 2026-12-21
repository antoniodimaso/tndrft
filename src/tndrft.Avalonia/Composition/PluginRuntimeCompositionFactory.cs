using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Loading;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Registry;
using tndrft.Extensibility.Services;
using tndrft.Infrastructure.Platform;
using tndrft.Plugin.SDK;
using tndrft.Presentation.Abstractions;
using tndrft.Presentation.Services;
using tndrft.UI.Contracts;
using tndrft.Plugin.UI.Contracts;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace tndrft.Avalonia.Composition;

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
