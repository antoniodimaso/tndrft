namespace MERD.Extensibility.Services;

/// <summary>Host-owned dependencies used by desktop composition; plug-ins receive PluginContext instead.</summary>
public sealed class MerdHostContext
{
    private readonly Dictionary<Type, object> _services = [];
    private bool _sealed;

    public void Add<T>(T service) where T : notnull => Add(typeof(T), service);

    public void Add(Type serviceType, object service)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(service);
        if (_sealed) throw new InvalidOperationException("The host context is sealed.");
        if (!serviceType.IsInstanceOfType(service))
            throw new ArgumentException($"Service instance does not implement '{serviceType.FullName}'.", nameof(service));
        if (!_services.TryAdd(serviceType, service))
            throw new InvalidOperationException($"Service '{serviceType.FullName}' is already registered.");
    }

    public T GetRequired<T>() where T : notnull
        => _services.GetValueOrDefault(typeof(T)) is T service
            ? service
            : throw new InvalidOperationException($"Required host service '{typeof(T).FullName}' is unavailable.");

    public void Seal() => _sealed = true;
}
