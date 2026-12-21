using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Registry;
using tndrft.Infrastructure.Platform;
using tndrft.Presentation.Services;
using tndrft.UI.Contracts;

namespace tndrft.Avalonia.Composition;

internal sealed record EditorUiComposition(
    TiptapDocumentMapper Mapper,
    NativeWebEditorGateway Editor,
    DocumentStateCoordinator StateCoordinator,
    WorkspaceNavigator Navigator,
    ToolPanelService ToolPanels,
    IEmbeddedWebAssetProvider WebAssets);

internal static class EditorUiCompositionFactory
{
    public static EditorUiComposition Create(
        AppPaths paths,
        IClock clock,
        IErrorHandler errors,
        IReadOnlyPluginRegistry plugins,
        DocumentSession session,
        AssetService assets)
    {
        var mapper = new TiptapDocumentMapper(plugins, errors);
        var editor = new NativeWebEditorGateway(errors, mapper);
        var stateCoordinator = new DocumentStateCoordinator();
        stateCoordinator.Register(editor.FlushAsync);
        var navigator = new WorkspaceNavigator(session, editor, stateCoordinator);
        var toolPanels = new ToolPanelService();
        IEmbeddedWebAssetProvider webAssets = new EditorAssetLocator(paths, clock);
        return new EditorUiComposition(mapper, editor, stateCoordinator, navigator, toolPanels, webAssets);
    }
}
