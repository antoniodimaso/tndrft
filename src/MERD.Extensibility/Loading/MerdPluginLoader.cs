using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using MERD.Extensibility;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;

namespace MERD.Extensibility.Loading;

public sealed class MerdPluginLoader : IDisposable
{
    private static readonly JsonSerializerOptions ManifestJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 32
    };

    private readonly List<PluginLoadContext> _contexts = [];
    private bool _disposed;

    public IReadOnlyList<Exception> LoadDirectory(
        string directory,
        Version applicationVersion,
        MerdPluginRegistry registry)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(applicationVersion);
        ArgumentNullException.ThrowIfNull(registry);

        if (!Directory.Exists(directory))
        {
            return [];
        }

        var errors = new List<Exception>();
        foreach (var pluginDirectory in Directory.EnumerateDirectories(directory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                LoadPackage(pluginDirectory, applicationVersion, registry);
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                errors.Add(new InvalidOperationException($"Could not load plug-in package '{Path.GetFileName(pluginDirectory)}'.", exception));
            }
        }
        return errors;
    }

    private void LoadPackage(string pluginDirectory, Version applicationVersion, MerdPluginRegistry registry)
    {
        var manifestPath = Path.Combine(pluginDirectory, "plugin.json");
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException("Plug-in manifest is missing.", manifestPath);
        }

        var info = new FileInfo(manifestPath);
        if (info.Length > 1024L * 1024L)
        {
            throw new InvalidDataException("Plug-in manifest is too large.");
        }

        var manifest = JsonSerializer.Deserialize<MerdPluginManifest>(File.ReadAllText(manifestPath), ManifestJson)
            ?? throw new InvalidDataException("Plug-in manifest is invalid.");
        manifest.Validate(pluginDirectory, applicationVersion);
        if (!manifest.Enabled)
        {
            registry.RecordDisabled(manifest.Metadata, pluginDirectory, "Disabled by manifest.");
            return;
        }

        var assemblyPath = MerdPluginManifest.ResolveContainedPath(pluginDirectory, manifest.EntryAssembly);
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException("Plug-in entry assembly is missing.", assemblyPath);
        }

        var context = new PluginLoadContext(assemblyPath);
        try
        {
            var assembly = context.LoadFromAssemblyPath(assemblyPath);
            var pluginType = ResolvePluginType(assembly, manifest.EntryType);
            var plugin = Activator.CreateInstance(pluginType) as IMerdPlugin
                ?? throw new InvalidDataException($"Type '{pluginType.FullName}' does not implement IMerdPlugin.");

            if (!string.Equals(plugin.Metadata.Id, manifest.Id, StringComparison.Ordinal)
                || !string.Equals(plugin.Metadata.Author, manifest.Author, StringComparison.Ordinal)
                || plugin.Metadata.Version != manifest.Metadata.Version)
            {
                throw new InvalidDataException("Plug-in metadata does not match plugin.json.");
            }

            registry.Register(new PackagedPlugin(plugin, manifest, pluginDirectory), pluginDirectory);
            _contexts.Add(context);
        }
        catch
        {
            context.Unload();
            throw;
        }
    }

    private static Type ResolvePluginType(Assembly assembly, string? configuredType)
    {
        if (!string.IsNullOrWhiteSpace(configuredType))
        {
            return assembly.GetType(configuredType, throwOnError: true, ignoreCase: false)!;
        }

        var candidates = assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IMerdPlugin).IsAssignableFrom(type))
            .ToArray();
        return candidates.Length switch
        {
            1 => candidates[0],
            0 => throw new InvalidDataException("No IMerdPlugin implementation was found."),
            _ => throw new InvalidDataException("Multiple IMerdPlugin implementations were found; entryType is required.")
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var context in _contexts)
        {
            context.Unload();
        }
        _contexts.Clear();
        GC.SuppressFinalize(this);
    }

    private sealed class PackagedPlugin(
        IMerdPlugin inner,
        MerdPluginManifest manifest,
        string pluginDirectory) : IMerdPlugin
    {
        public MerdPluginMetadata Metadata => inner.Metadata;

        public void Register(IMerdPluginRegistry registry)
        {
            inner.Register(registry);
            foreach (var extension in manifest.EditorExtensions)
            {
                registry.AddEditorExtension(new MerdEditorExtensionContribution(
                    $"{manifest.Id}.{extension.Id}",
                    MerdPluginManifest.ResolveContainedPath(pluginDirectory, extension.Script),
                    string.IsNullOrWhiteSpace(extension.Style)
                        ? null
                        : MerdPluginManifest.ResolveContainedPath(pluginDirectory, extension.Style),
                    extension.Order));
            }
        }
    }

    private sealed class PluginLoadContext(string mainAssemblyPath) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var name = assemblyName.Name ?? string.Empty;
            if (name.StartsWith("MERD.", StringComparison.Ordinal)
                || name.StartsWith("Avalonia", StringComparison.Ordinal)
                || name.StartsWith("CommunityToolkit.", StringComparison.Ordinal))
            {
                var shared = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly =>
                    string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal));
                if (shared is not null)
                {
                    return shared;
                }

                try
                {
                    return AssemblyLoadContext.Default.LoadFromAssemblyName(assemblyName);
                }
                catch (FileNotFoundException)
                {
                    return null;
                }
            }

            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }

        protected override nint LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path is null ? 0 : LoadUnmanagedDllFromPath(path);
        }
    }
}
