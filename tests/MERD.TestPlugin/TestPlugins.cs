using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;

namespace MERD.TestPlugin;

public sealed class ValidTestPlugin : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddCommand(new MerdCommandContribution(
            "test.fixture.command",
            "Fixture command",
            (_, _) => ValueTask.CompletedTask));
}

public sealed class FailingLifecyclePlugin : IMerdContributionProvider, IMerdPluginLifecycle
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddCommand(new MerdCommandContribution(
            "test.fixture.failing-command",
            "Failing fixture command",
            (_, _) => ValueTask.CompletedTask));

    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
        => ValueTask.FromException(new InvalidOperationException("Expected initialization failure."));

    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}

public sealed class SdkTestPlugin : IPluginContributionProvider
{
    public void RegisterContributions(IPluginContributionRegistry registry) { }
}
