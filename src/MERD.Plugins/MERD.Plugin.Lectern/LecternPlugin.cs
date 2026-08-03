using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Plugin.Lectern.Views;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.UI.Contracts;

namespace MERD.Plugin.Lectern;

public sealed class LecternPlugin : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddPanel(new MerdPanelContribution(
            "lectern", "Lectern", MerdPanelPlacement.Right, 620,
            services => new LecternView(
                services.GetRequiredService<DocumentSession>(),
                services.GetRequiredService<AssetService>(),
                services.GetRequiredService<IFileDialogService>(),
                services.GetRequiredService<IErrorHandler>(),
                services.GetRequiredService<IEmbeddedWebAssetProvider>()),
            300));
}
