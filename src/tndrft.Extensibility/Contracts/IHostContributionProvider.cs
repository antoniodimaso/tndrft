using tndrft.Extensibility.Registry;

namespace tndrft.Extensibility.Contracts;

public interface IHostContributionProvider
{
    void RegisterContributions(IPluginRegistry registry);
}
