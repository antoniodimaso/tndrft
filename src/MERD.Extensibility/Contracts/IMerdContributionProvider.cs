using MERD.Extensibility.Registry;

namespace MERD.Extensibility.Contracts;

public interface IMerdContributionProvider
{
    void RegisterContributions(IMerdPluginRegistry registry);
}
