using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Navigation;


public sealed class NavigationPlugin : IPluginContributionProvider, IPluginUiContributionProvider
{
    public const string PluginId = "antoniodim.merd.navigation";

    public void RegisterContributions(IPluginContributionRegistry registry)
        => registry.AddPanel(new PluginPanelContribution(
            "navigator", "Navigation", PluginPanelPlacement.Left, 260, 100));

    public void RegisterUiContributions(IPluginUiContributionRegistry registry)
        => registry.AddPanel(new PluginPanelProviderContribution("navigator", context =>
        {
            var panel = new NavigationPanel(context);
            return new MerdPluginPanelInstance(panel, null, panel);
        }));
}
