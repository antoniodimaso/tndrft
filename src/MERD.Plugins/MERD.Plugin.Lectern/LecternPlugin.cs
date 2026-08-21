using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Lectern;

public sealed class LecternPlugin : IPluginContributionProvider, IPluginUiContributionProvider
{
    public const string PluginId = "antoniodim.merd.lectern";

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddDocumentState(new PluginStateContribution(
            PluginId + ".state", LecternStateCodec.TypeId, LecternStateCodec.SchemaVersion,
            MinimumReadableSchemaVersion: 1,
            Migrations: [new PluginMigrationStep(1, LecternStateCodec.MigrateFromV1)],
            Validate: LecternStateCodec.Validate));
        registry.AddPanel(new PluginPanelContribution(
            "lectern", "Lectern", PluginPanelPlacement.Right, 620, 300));
    }

    public void RegisterUiContributions(IPluginUiContributionRegistry registry)
        => registry.AddPanel(new PluginPanelProviderContribution("lectern", context =>
        {
            var panel = new LecternPanel(context);
            return new MerdPluginPanelInstance(panel, null, panel);
        }));
}
