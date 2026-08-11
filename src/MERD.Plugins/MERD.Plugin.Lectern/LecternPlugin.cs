using MERD.Plugin.SDK;

namespace MERD.Plugin.Lectern;

public sealed class LecternPlugin : IPluginContributionProvider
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
}
