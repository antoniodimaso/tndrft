using MERD.Plugin.SDK;

namespace MERD.Extensibility.Contracts;

/// <summary>Host-owned UI adapters for SDK-only panel declarations.</summary>
public interface IMerdPluginPanelAdapterRegistry
{
    object CreateView(string pluginId, string panelId, PluginContext context);
}
