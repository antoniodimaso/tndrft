using MERD.Extensibility.Contributions;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Contracts;


public interface IMerdPluginContentAdapterRegistry
{
    MerdDocumentBlockContribution CreateBlock(
        string pluginId,
        PluginHostContentContribution contribution);
}
