using MERD.Extensibility.Contributions;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Contracts;

/// <summary>Host-owned rich editor mappers for SDK-only content declarations.</summary>
public interface IMerdPluginContentAdapterRegistry
{
    MerdDocumentBlockContribution CreateBlock(
        string pluginId,
        PluginHostContentContribution contribution);
}
