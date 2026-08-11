using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Contracts;

/// <summary>Registers declarative contributions exposed by a plug-in package.</summary>
public interface IMerdContributionProvider
{
    void RegisterContributions(IMerdPluginRegistry registry);
}

/// <summary>Optionally registers plug-in-owned singleton services during application composition.</summary>
public interface IMerdServiceContributor
{
    void RegisterServices(IMerdPluginServiceRegistry services);
}

/// <summary>Optional startup/shutdown notifications, invoked after the package has registered its services and contributions.</summary>
public interface IMerdPluginLifecycle
{
    ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default);
    ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

/// <summary>Versioned lifecycle contract for plug-ins migrated to PluginContext.</summary>
public interface IMerdPluginLifecycleV2
{
    ValueTask InitializeAsync(PluginContext context, CancellationToken cancellationToken = default);
    ValueTask ShutdownAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

public interface IMerdPluginServiceRegistry
{
    void AddSingleton(Type serviceType, object service);
}

public static class MerdPluginServiceRegistryExtensions
{
    public static void AddSingleton<T>(this IMerdPluginServiceRegistry services, T service) where T : notnull
        => services.AddSingleton(typeof(T), service);

    public static T GetRequiredService<T>(this IServiceProvider services) where T : notnull
        => services.GetService(typeof(T)) is T service
            ? service
            : throw new InvalidOperationException($"Required service '{typeof(T).FullName}' is unavailable.");
}

public enum MerdPluginOrigin
{
    Native,
    External
}

public enum MerdPluginState
{
    Discovered,
    Active,
    Disabled,
    Failed,
    Incompatible,
    Missing
}

public sealed record MerdPluginStatus(
    MerdPluginMetadata Metadata,
    MerdPluginState State,
    MerdPluginOrigin Origin,
    string PackagePath,
    IReadOnlyList<string> Capabilities,
    string? Diagnostic = null);

public interface IMerdStateFlushParticipant
{
    Task FlushStateAsync(CancellationToken cancellationToken = default);
}

public interface IMerdThemeParticipant
{
    void SetTheme(IReadOnlyDictionary<string, string> colors);
}
