using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.Plugin.Lectern;

public sealed class LecternPlugin : IPluginContributionProvider, IPluginUiContributionProvider
{
    public const string PluginId = "antoniodim.tndrft.lectern";
    private const string OpenPdfCommandId = PluginId + ".open-pdf";
    private LecternPanel? _panel;

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddDocumentState(new PluginStateContribution(
            PluginId + ".state", LecternStateCodec.TypeId, LecternStateCodec.SchemaVersion,
            MinimumReadableSchemaVersion: 1,
            Migrations: [new PluginMigrationStep(1, LecternStateCodec.MigrateFromV1)],
            Validate: LecternStateCodec.Validate));
        registry.AddPanel(new PluginPanelContribution(
            "lectern", "Lectern", PluginPanelPlacement.Right, 620, 300));
        registry.AddCommand(new PluginCommandContribution(
            OpenPdfCommandId,
            "Open PDF",
            async (_, cancellationToken) => { if (_panel is not null) await _panel.OpenPdfAsync(cancellationToken); },
            Order: 300));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.open-pdf", "lectern", "Open PDF…", OpenPdfCommandId, 300));
    }

    public void RegisterUiContributions(IPluginUiContributionRegistry registry)
        => registry.AddPanel(new PluginPanelProviderContribution("lectern", context =>
        {
            var panel = new LecternPanel(context);
            _panel = panel;
            return new PluginPanelInstance(panel, null, panel);
        }));
}
