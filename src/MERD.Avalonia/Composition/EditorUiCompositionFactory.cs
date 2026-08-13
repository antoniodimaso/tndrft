using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.Extensibility.Registry;
using MERD.Infrastructure.Platform;
using MERD.Presentation.Services;
using MERD.UI.Contracts;

namespace MERD.Avalonia.Composition;

internal sealed record EditorUiComposition(
    TiptapDocumentMapper Mapper,
    NativeWebEditorGateway Editor,
    DocumentStateCoordinator StateCoordinator,
    WorkspaceNavigator Navigator,
    MerdToolPanelService ToolPanels,
    IEmbeddedWebAssetProvider WebAssets);

internal static class EditorUiCompositionFactory
{
    public static EditorUiComposition Create(
        AppPaths paths,
        IClock clock,
        IErrorHandler errors,
        IReadOnlyMerdPluginRegistry plugins,
        DocumentSession session,
        AssetService assets)
    {
        var mapper = new TiptapDocumentMapper(plugins, errors);
        var editor = new NativeWebEditorGateway(errors, mapper);
        var stateCoordinator = new DocumentStateCoordinator();
        stateCoordinator.Register(editor.FlushAsync);
        var navigator = new WorkspaceNavigator(session, editor, stateCoordinator);
        var toolPanels = new MerdToolPanelService();
        IEmbeddedWebAssetProvider webAssets = new EditorAssetLocator(paths, clock, errors);
        return new EditorUiComposition(mapper, editor, stateCoordinator, navigator, toolPanels, webAssets);
    }
}
