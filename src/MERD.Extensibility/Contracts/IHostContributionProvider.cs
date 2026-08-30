using MERD.Extensibility.Registry;

namespace MERD.Extensibility.Contracts;

public interface IHostContributionProvider
{
    void RegisterContributions(IPluginRegistry registry);
}
