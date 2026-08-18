using MERD.Plugin.SDK;

namespace MERD.Plugin.Navigation;


public sealed class NavigationPlugin : IPluginContributionProvider
{
    public const string PluginId = "antoniodim.merd.navigation";

    public void RegisterContributions(IPluginContributionRegistry registry)
        => registry.AddPanel(new PluginPanelContribution(
            "navigator", "Navigation", PluginPanelPlacement.Left, 260, 100));
}
