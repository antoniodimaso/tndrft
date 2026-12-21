using tndrft.Plugin.SDK;

namespace tndrft.TestPlugin;

public sealed class ValidTestPlugin : IPluginContributionProvider
{
    public void RegisterContributions(IPluginContributionRegistry registry)
        => registry.AddCommand(new PluginCommandContribution(
            "test.fixture.command",
            "Fixture command",
            (_, _) => ValueTask.CompletedTask));
}

public sealed class FailingLifecyclePlugin : IPluginContributionProvider, IPluginLifecycle
{
    public void RegisterContributions(IPluginContributionRegistry registry)
        => registry.AddCommand(new PluginCommandContribution(
            "test.fixture.failing-command",
            "Failing fixture command",
            (_, _) => ValueTask.CompletedTask));

    public ValueTask InitializeAsync(PluginContext context, CancellationToken cancellationToken = default)
        => ValueTask.FromException(new InvalidOperationException("Expected initialization failure."));

    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}

public sealed class SdkTestPlugin : IPluginContributionProvider
{
    public void RegisterContributions(IPluginContributionRegistry registry) { }
}

public sealed class HangingLifecyclePlugin : IPluginContributionProvider, IPluginLifecycle
{
    public void RegisterContributions(IPluginContributionRegistry registry)
        => registry.AddCommand(new PluginCommandContribution(
            "test.fixture.hanging-command",
            "Hanging fixture command",
            (_, _) => ValueTask.CompletedTask));

    public async ValueTask InitializeAsync(PluginContext context, CancellationToken cancellationToken = default)
        => await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
}
