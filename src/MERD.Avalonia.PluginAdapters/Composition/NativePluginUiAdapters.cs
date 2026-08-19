using Avalonia.Controls;
using MERD.Avalonia.PluginAdapters.Dictionary;
using MERD.Avalonia.PluginAdapters.Navigation;
using MERD.Avalonia.PluginAdapters.Lectern;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Plugin.Dictionary;
using MERD.Plugin.Navigation;
using MERD.Plugin.Lectern;
using MERD.UI.Contracts;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.Composition;

public sealed class NativePluginUiAdapters(
    DocumentSession session,
    DocumentStructureService structure,
    IDocumentStateCoordinator stateCoordinator,
    IMerdWorkspaceNavigator navigator,
    IErrorHandler errors,
    AssetService assets,
    IFileDialogService files,
    IEmbeddedWebAssetProvider webAssets) :
    IMerdPluginPanelAdapterRegistry,
    IMerdPluginContentAdapterRegistry
{
    public MerdPluginPanelInstance CreatePanel(string pluginId, string panelId, PluginContext context)
    {
        Control view = (pluginId, panelId) switch
        {
            (DictionaryPlugin.PluginId, "dictionary") => new DictionaryView(context),
            (NavigationPlugin.PluginId, "navigator") => new DocumentNavigatorView(
                context, session, structure, stateCoordinator, navigator, errors),
            (LecternPlugin.PluginId, "lectern") => new LecternView(
                session, assets, files, errors, webAssets),
            _ => throw new InvalidOperationException($"Unknown native panel adapter '{pluginId}/{panelId}'.")
        };
        return new MerdPluginPanelInstance(
            view,
            view.DataContext,
            view as IDisposable
            ?? throw new InvalidOperationException($"Panel '{pluginId}/{panelId}' has no explicit lifetime."));
    }

    public MerdDocumentBlockContribution CreateBlock(
        string pluginId,
        PluginHostContentContribution contribution)
    {
        if (pluginId != DictionaryPlugin.PluginId || contribution.AdapterId != "dictionary-definition")
            throw new InvalidOperationException($"Unknown native content adapter '{pluginId}/{contribution.AdapterId}'.");
        return new MerdDocumentBlockContribution(
            contribution.Id, contribution.TypeId, contribution.CurrentSchemaVersion,
            contribution.EditorNodeType, Order: contribution.Order,
            MinimumReadableSchemaVersion: contribution.MinimumReadableSchemaVersion,
            ToEditorNodeWithContext: DefinitionContentAdapter.ToEditor,
            FromEditorNodeWithContext: DefinitionContentAdapter.FromEditor,
            ValidateContent: contribution.Validate is null
                ? null
                : block => contribution.Validate(new PluginContentValue(
                    block.Id,
                    block.Data,
                    block.AssetIds,
                    block.Fallback is null
                        ? null
                        : new PluginFallback(block.Fallback.Label, block.Fallback.PlainText),
                    block.ExtensionData)));
    }
}
