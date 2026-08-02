using MERD.Application.Abstractions;
using MERD.Plugin.Navigation.Views;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Presentation.ViewModels;

namespace MERD.Plugin.Navigation;

public sealed class NavigationPlugin : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddPanel(new MerdPanelContribution(
            "navigator", "Navigation", MerdPanelPlacement.Left, 260,
            services => new DocumentNavigatorView(
                services.GetRequiredService<MainWindowViewModel>(),
                services.GetRequiredService<IErrorHandler>()),
            100));
}
