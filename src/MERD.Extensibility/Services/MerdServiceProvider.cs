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
        private readonly List<(Type Type, object Service)> _added = [];
        private bool _committed;
        private bool _disposed;

        public void AddSingleton(Type serviceType, object service)
        {
            owner.Add(serviceType, service);
            _added.Add((serviceType, service));
        }

        public void Commit() => _committed = true;

        public void Dispose()
        {
            if (_committed || _disposed) return;
            _disposed = true;
            foreach (var (type, service) in _added.AsEnumerable().Reverse())
            {
                if (owner._services.TryGetValue(type, out var registered)
                    && ReferenceEquals(registered, service))
                {
                    owner._services.Remove(type);
                }
                if (service is IDisposable disposable) disposable.Dispose();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var (type, service) in _added.AsEnumerable().Reverse())
            {
                if (owner._services.TryGetValue(type, out var registered)
                    && ReferenceEquals(registered, service))
                {
                    owner._services.Remove(type);
                }
                if (service is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                }
                else if (service is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }
    }
}
