using System.Reflection;
using System.Runtime.Loader;

namespace MERD.Extensibility.Loading;

public sealed class PluginAssemblySharingPolicy
{
    private readonly IReadOnlySet<string> _sharedAssemblyNames;

    private PluginAssemblySharingPolicy(IReadOnlySet<string> sharedAssemblyNames)
        => _sharedAssemblyNames = sharedAssemblyNames;

    public static PluginAssemblySharingPolicy CreateForContractAssemblies(params Assembly[] contractAssemblies)
    {
        ArgumentNullException.ThrowIfNull(contractAssemblies);
        if (contractAssemblies.Length == 0 || contractAssemblies.Any(assembly => assembly is null))
            throw new ArgumentException("At least one contract assembly is required.", nameof(contractAssemblies));

        var names = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<Assembly>(contractAssemblies.Distinct());
        while (pending.TryDequeue(out var assembly))
        {
            var name = assembly.GetName().Name
                ?? throw new InvalidOperationException("A contract assembly has no simple name.");
            if (!names.Add(name)) continue;

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                var referencedName = reference.Name
                    ?? throw new InvalidOperationException("A contract dependency has no simple name.");
                if (names.Contains(referencedName)) continue;
                var loaded = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(candidate =>
                    string.Equals(candidate.GetName().Name, referencedName, StringComparison.Ordinal))
                    ?? AssemblyLoadContext.Default.LoadFromAssemblyName(reference);
                pending.Enqueue(loaded);
            }
        }

        return new PluginAssemblySharingPolicy(names);
    }

    public bool IsShared(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);
        return assemblyName.Name is { } name && _sharedAssemblyNames.Contains(name);
    }
}

public sealed class PluginDependencyResolutionException : FileNotFoundException
{
    public PluginDependencyResolutionException(string assemblyName)
        : base($"Plug-in dependency '{assemblyName}' is neither a declared shared contract nor present in the package.")
        => AssemblyName = assemblyName;

    public string AssemblyName { get; }
}
