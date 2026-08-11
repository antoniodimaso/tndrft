using MERD.Avalonia.PluginAdapters.Dictionary;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Plugin.Dictionary;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.Composition;

internal sealed class NativePluginUiAdapters :
    IMerdPluginPanelAdapterRegistry,
    IMerdPluginContentAdapterRegistry
{
    public object CreateView(string pluginId, string panelId, PluginContext context)
        => (pluginId, panelId) switch
        {
            (DictionaryPlugin.PluginId, "dictionary") => new DictionaryView(context),
            _ => throw new InvalidOperationException($"Unknown native panel adapter '{pluginId}/{panelId}'.")
        };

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
            FromEditorNodeWithContext: DefinitionContentAdapter.FromEditor);
    }
}
