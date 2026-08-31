using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Navigation;


public sealed class NavigationPlugin : IPluginContributionProvider, IPluginUiContributionProvider
{
    public const string PluginId = "antoniodim.merd.navigation";
    private const string NewChapterCommandId = PluginId + ".new-chapter";
    private const string NewPageCommandId = PluginId + ".new-page";
    private const string RenameSelectedCommandId = PluginId + ".rename-selected";
    private const string DeleteSelectedCommandId = PluginId + ".delete-selected";
    private NavigationPanel? _panel;

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddCommand(new PluginCommandContribution(
            NewChapterCommandId, "New chapter",
            async (_, _) => { if (_panel is not null) await _panel.CreateChapterAtRootAsync(); },
            Order: 100));
        registry.AddCommand(new PluginCommandContribution(
            NewPageCommandId, "New page",
            async (_, _) => { if (_panel is not null) await _panel.CreatePageAtRootAsync(); },
            Order: 101));
        registry.AddCommand(new PluginCommandContribution(
            RenameSelectedCommandId, "Rename selected",
            async (_, _) => { if (_panel is not null) await _panel.RenameSelectedAsync(); },
            Order: 102));
        registry.AddCommand(new PluginCommandContribution(
            DeleteSelectedCommandId, "Delete selected",
            async (_, _) => { if (_panel is not null) await _panel.DeleteSelectedAsync(); },
            Order: 103));
        registry.AddPanel(new PluginPanelContribution(
            "navigator", "Navigation", PluginPanelPlacement.Left, 260, 100));
        registry.AddAppearance(new PluginAppearanceContribution(
            PluginId + ".appearance.navigator",
            "Navigation",
            PluginAppearanceSurfaceKind.Panel,
            "navigator",
            [
                new PluginThemeColorSlot(
                    PluginThemeSlots.Background,
                    "Chapters and pages background",
                    "Content",
                    PluginThemeRole.Background,
                    LegacyKeys: ["PanelBrush"]),
                new PluginThemeColorSlot(
                    PluginThemeSlots.Text,
                    "Navigator text",
                    "Content",
                    PluginThemeRole.Text,
                    LegacyKeys: ["PanelTextBrush"])
            ],
            100));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.new-chapter", "navigator", "New chapter", NewChapterCommandId, 100));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.new-page", "navigator", "New page", NewPageCommandId, 101));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.rename", "navigator", "Rename selected", RenameSelectedCommandId, 102, BeginGroup: true));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.delete", "navigator", "Delete selected", DeleteSelectedCommandId, 103));
    }

    public void RegisterUiContributions(IPluginUiContributionRegistry registry)
        => registry.AddPanel(new PluginPanelProviderContribution("navigator", context =>
        {
            var panel = new NavigationPanel(context);
            _panel = panel;
            return new PluginPanelInstance(panel, null, panel);
        }));
}
