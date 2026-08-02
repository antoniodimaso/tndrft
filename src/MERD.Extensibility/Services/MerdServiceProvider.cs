using MERD.Extensibility.Contracts;

namespace MERD.Extensibility.Services;

public sealed class MerdServiceProvider : IServiceProvider, IMerdPluginServiceRegistry
{
    private readonly Dictionary<Type, object> _services = [];
    private bool _sealed;

    public void Add<T>(T service) where T : notnull
    {
        if (_sealed)
        {
            throw new InvalidOperationException("The service provider is sealed.");
        }

        if (!_services.TryAdd(typeof(T), service))
        {
            throw new InvalidOperationException($"Service '{typeof(T).FullName}' is already registered.");
        }
    }

    public void Add(Type serviceType, object service)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(service);
        if (_sealed)
        {
            throw new InvalidOperationException("The service provider is sealed.");
        }
        if (!serviceType.IsInstanceOfType(service))
        {
            throw new ArgumentException($"Service instance does not implement '{serviceType.FullName}'.", nameof(service));
        }
        if (!_services.TryAdd(serviceType, service))
        {
            throw new InvalidOperationException($"Service '{serviceType.FullName}' is already registered.");
        }
    }

    public void AddSingleton(Type serviceType, object service) => Add(serviceType, service);

    public object? GetService(Type serviceType)
        => _services.GetValueOrDefault(serviceType);

    public T GetRequired<T>() where T : notnull
        => GetService(typeof(T)) is T service
            ? service
            : throw new InvalidOperationException($"Required service '{typeof(T).FullName}' is unavailable.");

    public void Seal() => _sealed = true;

    internal PluginServiceRegistrationScope BeginPluginScope() => new(this);

    internal sealed class PluginServiceRegistrationScope(MerdServiceProvider owner) : IMerdPluginServiceRegistry, IDisposable
    {
        private readonly List<Type> _added = [];
        private bool _committed;

        public void AddSingleton(Type serviceType, object service)
        {
            owner.Add(serviceType, service);
            _added.Add(serviceType);
        }

        public void Commit() => _committed = true;

        public void Dispose()
        {
            if (_committed) return;
            foreach (var type in _added)
            {
                owner._services.Remove(type);
            }
        }
    }
}
