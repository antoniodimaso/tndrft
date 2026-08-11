using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Diagnostics;
using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Loading;

public sealed record MerdPluginSource(string Directory, MerdPluginOrigin Origin, bool CreateIfMissing = false);

public sealed class MerdPluginLoader : IAsyncDisposable
{
    private const int MaxPackagesPerSource = 1_000;
    private static readonly JsonSerializerOptions ManifestJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 32
    };

    private readonly List<PluginLoadContext> _contexts = [];
    private readonly List<LoadedLifecycle> _lifecycles = [];
    private readonly List<LoadedSdkLifecycle> _sdkLifecycles = [];
    private readonly List<LoadedSdkContext> _sdkContexts = [];
    private readonly List<MerdServiceProvider.PluginServiceRegistrationScope> _serviceScopes = [];
    private readonly string _verifiedCacheDirectory;
    private readonly IClock _clock;
    private Action<Exception, string>? _reportError;
    private bool _disposed;

    public MerdPluginLoader(string? verifiedCacheDirectory = null, IClock? clock = null)
    {
        _verifiedCacheDirectory = Path.GetFullPath(verifiedCacheDirectory ?? Path.Combine(
            Path.GetTempPath(),
            "MERD",
            "VerifiedPlugins",
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        _clock = clock ?? new UtcClock();
    }

    public async Task<MerdPluginCatalog> LoadAsync(
        IEnumerable<MerdPluginSource> sources,
        Version applicationVersion,
        MerdPluginRegistry registry,
        MerdServiceProvider services,
        IMerdPluginSettingsStore settingsStore,
        Action<Exception, string>? reportError = null,
        Func<string, PluginContext>? pluginContextFactory = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(applicationVersion);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settingsStore);
        _reportError = reportError;

        MerdPluginSettings settings;
        try
        {
            settings = await settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            reportError?.Invoke(exception, "read plug-in settings");
            settings = new MerdPluginSettings();
        }

        var entries = new List<MerdPluginCatalogEntry>();
        var discoveredIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<string> packages;
            try
            {
                if (!Directory.Exists(source.Directory) && source.CreateIfMissing)
                {
                    Directory.CreateDirectory(source.Directory);
                }
                if (!Directory.Exists(source.Directory))
                {
                    continue;
                }
                var discoveredPackages = Directory.EnumerateDirectories(source.Directory)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .Take(MaxPackagesPerSource + 1)
                    .ToArray();
                if (discoveredPackages.Length > MaxPackagesPerSource)
                {
                    throw new InvalidDataException($"A plug-in source cannot contain more than {MaxPackagesPerSource} packages.");
                }
                packages = discoveredPackages;
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                reportError?.Invoke(exception, $"scan {source.Origin.ToString().ToLowerInvariant()} plug-in directory '{source.Directory}'");
                continue;
            }

            foreach (var packagePath in packages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                MerdPluginManifest? manifest = null;
                try
                {
                    manifest = ReadManifest(packagePath, source.Origin);
                    if (!discoveredIds.Add(manifest.Id))
                    {
                        throw new InvalidDataException($"Duplicate plug-in identifier '{manifest.Id}'.");
                    }

                    var configuredEnabled = IsConfiguredEnabled(settings, manifest.Id, source.Origin, packagePath);
                    if (!manifest.IsCompatibleWith(applicationVersion))
                    {
                        var diagnostic = $"Requires MERD {manifest.MinimumMerdVersion} or newer; installed version is {applicationVersion}.";
                        registry.RecordUnavailable(
                            manifest.Metadata,
                            MerdPluginState.Incompatible,
                            source.Origin,
                            packagePath,
                            manifest.Capabilities,
                            diagnostic);
                        entries.Add(ToCatalogEntry(registry.Plugins.Single(item => item.Metadata.Id == manifest.Id), configuredEnabled));
                        reportError?.Invoke(new InvalidDataException(diagnostic), $"load plug-in '{manifest.Id}'");
                        continue;
                    }

                    if (!configuredEnabled)
                    {
                        var diagnostic = source.Origin == MerdPluginOrigin.External
                            ? "External plug-ins are disabled until their current package fingerprint is explicitly trusted. Re-enable this package after every package change; restart is required."
                            : "Disabled in user settings; restart required after changing it.";
                        registry.RecordDisabled(
                            manifest.Metadata,
                            source.Origin,
                            packagePath,
                            manifest.Capabilities,
                            diagnostic);
                        entries.Add(ToCatalogEntry(registry.Plugins.Single(item => item.Metadata.Id == manifest.Id), configuredEnabled));
                        continue;
                    }

                    var loadPath = packagePath;
                    if (source.Origin == MerdPluginOrigin.External)
                    {
                        var trustedHash = settings.TrustedPackageHashes[manifest.Id];
                        loadPath = PrepareVerifiedPackage(
                            packagePath,
                            manifest.Id,
                            trustedHash,
                            cancellationToken);
                        var verifiedManifest = ReadManifest(loadPath, source.Origin);
                        if (!string.Equals(verifiedManifest.Id, manifest.Id, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException("The verified plug-in identity does not match the discovered package.");
                        }
                        manifest = verifiedManifest;
                    }

                    await LoadPackageAsync(
                        loadPath,
                        packagePath,
                        manifest,
                        source.Origin,
                        registry,
                        services,
                        pluginContextFactory,
                        cancellationToken).ConfigureAwait(false);
                    entries.Add(ToCatalogEntry(registry.Plugins.Single(item => item.Metadata.Id == manifest.Id), configuredEnabled));
                }
                catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
                {
                    if (manifest is not null && discoveredIds.Contains(manifest.Id)
                        && !entries.Any(item => item.Metadata.Id == manifest.Id))
                    {
                        var status = registry.Plugins.FirstOrDefault(item => item.Metadata.Id == manifest.Id);
                        if (status is null)
                        {
                            registry.RecordUnavailable(
                                manifest.Metadata,
                                MerdPluginState.Failed,
                                source.Origin,
                                packagePath,
                                manifest.Capabilities,
                                exception.Message);
                            status = registry.Plugins.Single(item => item.Metadata.Id == manifest.Id);
                        }
                        var configuredEnabled = IsConfiguredEnabled(settings, manifest.Id, source.Origin, packagePath);
                        entries.Add(ToCatalogEntry(status, configuredEnabled));
                    }
                    reportError?.Invoke(
                        new InvalidOperationException(
                            $"Could not load plug-in package '{Path.GetFileName(Path.TrimEndingDirectorySeparator(packagePath))}'.",
                            exception),
                        "load a plug-in");
                }
            }
        }

        foreach (var missingId in settings.Enabled.Keys.Where(id => !discoveredIds.Contains(id)).OrderBy(id => id, StringComparer.Ordinal))
        {
            reportError?.Invoke(
                new FileNotFoundException($"Configured plug-in '{missingId}' is no longer installed."),
                "reconcile plug-in settings");
        }

        return new MerdPluginCatalog(entries, settings, settingsStore);
    }

    private string PrepareVerifiedPackage(
        string packagePath,
        string pluginId,
        string trustedHash,
        CancellationToken cancellationToken)
    {
        if (trustedHash.Length != 64 || trustedHash.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new InvalidDataException("The trusted plug-in fingerprint is invalid.");
        }

        var pluginCache = Path.Combine(
            _verifiedCacheDirectory,
            MerdPluginManifest.GetCacheDirectoryName(pluginId));
        var destination = Path.Combine(pluginCache, trustedHash.ToUpperInvariant());
        Directory.CreateDirectory(pluginCache);
        if (Directory.Exists(destination))
        {
            if (string.Equals(
                    ExternalPluginTrust.ComputeHash(destination),
                    trustedHash,
                    StringComparison.OrdinalIgnoreCase))
            {
                Directory.SetLastWriteTimeUtc(destination, _clock.UtcNow.UtcDateTime);
                CleanupVerifiedVersions(pluginCache, destination);
                return destination;
            }
            Directory.Delete(destination, recursive: true);
        }

        var temporary = Path.Combine(pluginCache, $".{trustedHash}.{Guid.NewGuid():N}.tmp");
        try
        {
            ExternalPluginTrust.CopyVerifiedPackage(
                packagePath,
                temporary,
                trustedHash,
                cancellationToken);
            try
            {
                Directory.Move(temporary, destination);
            }
            catch (IOException) when (Directory.Exists(destination)
                && string.Equals(
                    ExternalPluginTrust.ComputeHash(destination),
                    trustedHash,
                    StringComparison.OrdinalIgnoreCase))
            {
                Directory.Delete(temporary, recursive: true);
            }
            CleanupVerifiedVersions(pluginCache, destination);
            return destination;
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    private void CleanupVerifiedVersions(string pluginCache, string activePath)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string[] stale;
        try
        {
            stale = Directory.EnumerateDirectories(pluginCache)
                .Where(path => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(activePath), comparison))
                .Where(path => !path.EndsWith(".tmp", comparison))
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .Skip(1)
                .ToArray();
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            _reportError?.Invoke(exception, "scan the verified plug-in cache");
            return;
        }
        foreach (var path in stale)
        {
            TryDeleteCacheDirectory(path);
        }

        var cutoff = _clock.UtcNow.UtcDateTime.AddDays(-1);
        try
        {
            foreach (var path in Directory.EnumerateDirectories(pluginCache, "*.tmp", SearchOption.TopDirectoryOnly))
            {
                if (Directory.GetLastWriteTimeUtc(path) < cutoff)
                {
                    TryDeleteCacheDirectory(path);
                }
            }
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            _reportError?.Invoke(exception, "scan temporary verified plug-in cache entries");
        }
    }

    private void TryDeleteCacheDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            _reportError?.Invoke(exception, "clean the verified plug-in cache");
        }
    }

    private static bool IsConfiguredEnabled(
        MerdPluginSettings settings,
        string pluginId,
        MerdPluginOrigin origin,
        string packagePath)
    {
        if (origin == MerdPluginOrigin.Native)
        {
            return !settings.Enabled.TryGetValue(pluginId, out var enabled) || enabled;
        }
        return settings.Enabled.TryGetValue(pluginId, out var externalEnabled)
            && externalEnabled
            && ExternalPluginTrust.Matches(settings, pluginId, packagePath);
    }

    private static MerdPluginManifest ReadManifest(string packagePath, MerdPluginOrigin origin)
    {
        var manifestPath = Path.Combine(packagePath, "plugin.json");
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
        manifest.Validate(packagePath, origin);
        return manifest;
    }

    private async Task LoadPackageAsync(
        string packagePath,
        string catalogPackagePath,
        MerdPluginManifest manifest,
        MerdPluginOrigin origin,
        MerdPluginRegistry registry,
        MerdServiceProvider services,
        Func<string, PluginContext>? pluginContextFactory,
        CancellationToken cancellationToken)
    {
        var assemblyPath = MerdPluginManifest.ResolveContainedPath(packagePath, manifest.EntryPoint.Assembly);
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException("Plug-in entry assembly is missing.", assemblyPath);
        }

        var context = new PluginLoadContext(assemblyPath);
        PluginContext? sdkContext = null;
        using var serviceScope = services.BeginPluginScope();
        try
        {
            var assembly = context.LoadFromAssemblyPath(assemblyPath);
            var entryType = assembly.GetType(manifest.EntryPoint.Type, throwOnError: true, ignoreCase: false)!;
            if (entryType.IsAbstract || entryType.GetConstructor(Type.EmptyTypes) is null)
            {
                throw new InvalidDataException($"Plug-in entry point '{manifest.EntryPoint.Type}' must be a concrete type with a public parameterless constructor.");
            }
            var instance = Activator.CreateInstance(entryType)
                ?? throw new InvalidDataException($"Plug-in entry point '{manifest.EntryPoint.Type}' could not be created.");
            if (instance is not IMerdContributionProvider
                && instance is not IPluginContributionProvider
                && instance is not IMerdServiceContributor
                && instance is not IMerdPluginLifecycle
                && instance is not IPluginLifecycle)
            {
                throw new InvalidDataException(
                    $"Plug-in entry point '{manifest.EntryPoint.Type}' does not implement a MERD capability contract.");
            }

            ValidateEntrypointCapabilities(instance, manifest);
            sdkContext = instance is IPluginContributionProvider or IPluginLifecycle
                ? pluginContextFactory?.Invoke(manifest.Id)
                : null;
            if (instance is IPluginContributionProvider or IPluginLifecycle && sdkContext is null)
            {
                throw new InvalidDataException(
                    $"Plug-in '{manifest.Id}' requires the versioned PluginContext SDK.");
            }

            if (instance is IMerdServiceContributor serviceContributor)
            {
                serviceContributor.RegisterServices(serviceScope);
            }
            if (instance is IPluginContributionProvider sdkContributions)
            {
                registry.Register(
                    manifest.Metadata,
                    origin,
                    catalogPackagePath,
                    manifest.Capabilities,
                    new PackagedContributionProvider(
                        new SdkContributionProviderAdapter(manifest.Id, sdkContext!, services, sdkContributions),
                        manifest,
                        packagePath));
            }
            else if (instance is IMerdContributionProvider contributions)
            {
                registry.Register(
                    manifest.Metadata,
                    origin,
                    catalogPackagePath,
                    manifest.Capabilities,
                    new PackagedContributionProvider(contributions, manifest, packagePath));
            }
            else
            {
                registry.Register(
                    manifest.Metadata,
                    origin,
                    catalogPackagePath,
                    manifest.Capabilities,
                    new PackagedContributionProvider(null, manifest, packagePath));
            }

            if (instance is IPluginLifecycle sdkLifecycle)
            {
                try
                {
                    await sdkLifecycle.InitializeAsync(sdkContext!, cancellationToken).ConfigureAwait(false);
                    _sdkLifecycles.Add(new LoadedSdkLifecycle(manifest.Id, sdkLifecycle));
                }
                catch
                {
                    registry.Fail(manifest.Id, "Plug-in initialization failed.");
                    throw;
                }
            }
            else if (instance is IMerdPluginLifecycle lifecycle)
            {
                try
                {
                    await lifecycle.InitializeAsync(services, cancellationToken).ConfigureAwait(false);
                    _lifecycles.Add(new LoadedLifecycle(manifest.Id, lifecycle));
                }
                catch
                {
                    registry.Fail(manifest.Id, "Plug-in initialization failed.");
                    throw;
                }
            }

            serviceScope.Commit();
            _serviceScopes.Add(serviceScope);
            if (sdkContext is not null) _sdkContexts.Add(new LoadedSdkContext(manifest.Id, sdkContext));
            _contexts.Add(context);
        }
        catch
        {
            if (sdkContext is not null) await DisposeSdkContextAsync(sdkContext).ConfigureAwait(false);
            await serviceScope.DisposeAsync().ConfigureAwait(false);
            context.Unload();
            throw;
        }
    }

    private static void ValidateEntrypointCapabilities(object instance, MerdPluginManifest manifest)
    {
        if (instance is IMerdServiceContributor && !manifest.Capabilities.Contains("services", StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                $"Plug-in '{manifest.Id}' registers services without declaring capability 'services'.");
        }
        if ((instance is IMerdPluginLifecycle || instance is IPluginLifecycle)
            && !manifest.Capabilities.Contains("lifecycle", StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                $"Plug-in '{manifest.Id}' has a lifecycle without declaring capability 'lifecycle'.");
        }
    }

    private static MerdPluginCatalogEntry ToCatalogEntry(MerdPluginStatus status, bool configuredEnabled)
        => new(
            status.Metadata,
            status.Origin,
            status.State,
            status.State == MerdPluginState.Active,
            configuredEnabled,
            status.Capabilities,
            status.PackagePath,
            status.Diagnostic);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        var stopwatch = Stopwatch.StartNew();
        var shutdownTimeout = TimeSpan.FromSeconds(10);
        foreach (var loaded in _lifecycles.AsEnumerable().Reverse())
        {
            var remaining = shutdownTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                _reportError?.Invoke(
                    new TimeoutException("The global plug-in shutdown timeout expired."),
                    "shut down plug-ins");
                break;
            }
            try
            {
                using var cancellation = new CancellationTokenSource(remaining);
                await loaded.Lifecycle.ShutdownAsync(cancellation.Token)
                    .AsTask()
                    .WaitAsync(remaining)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException exception)
            {
                _reportError?.Invoke(exception, $"shut down plug-in '{loaded.PluginId}'");
                break;
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                _reportError?.Invoke(exception, $"shut down plug-in '{loaded.PluginId}'");
            }
        }
        _lifecycles.Clear();
        foreach (var loaded in _sdkLifecycles.AsEnumerable().Reverse())
        {
            var remaining = shutdownTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                _reportError?.Invoke(
                    new TimeoutException("The global plug-in shutdown timeout expired."),
                    "shut down plug-ins");
                break;
            }
            try
            {
                using var cancellation = new CancellationTokenSource(remaining);
                await loaded.Lifecycle.ShutdownAsync(cancellation.Token)
                    .AsTask()
                    .WaitAsync(remaining)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException exception)
            {
                _reportError?.Invoke(exception, $"shut down plug-in '{loaded.PluginId}'");
                break;
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                _reportError?.Invoke(exception, $"shut down plug-in '{loaded.PluginId}'");
            }
        }
        _sdkLifecycles.Clear();
        foreach (var loaded in _sdkContexts.AsEnumerable().Reverse())
        {
            var remaining = shutdownTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                _reportError?.Invoke(
                    new TimeoutException("The global plug-in context disposal timeout expired."),
                    "dispose plug-in contexts");
                break;
            }
            try
            {
                await DisposeSdkContextAsync(loaded.Context).AsTask().WaitAsync(remaining).ConfigureAwait(false);
            }
            catch (TimeoutException exception)
            {
                _reportError?.Invoke(exception, $"dispose plug-in context '{loaded.PluginId}'");
                break;
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                _reportError?.Invoke(exception, $"dispose plug-in context '{loaded.PluginId}'");
            }
        }
        _sdkContexts.Clear();
        foreach (var scope in _serviceScopes.AsEnumerable().Reverse())
        {
            var remaining = shutdownTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                _reportError?.Invoke(
                    new TimeoutException("The global plug-in service disposal timeout expired."),
                    "dispose plug-in services");
                break;
            }
            try
            {
                await scope.DisposeAsync().AsTask().WaitAsync(remaining).ConfigureAwait(false);
            }
            catch (TimeoutException exception)
            {
                _reportError?.Invoke(exception, "dispose plug-in services");
                break;
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                _reportError?.Invoke(exception, "dispose plug-in services");
            }
        }
        _serviceScopes.Clear();
        foreach (var context in _contexts) context.Unload();
        _contexts.Clear();
        GC.SuppressFinalize(this);
    }

    private static async ValueTask DisposeSdkContextAsync(PluginContext context)
    {
        object[] capabilities =
        [
            context.Documents, context.Editor, context.Assets, context.Interactions,
            context.Settings, context.Logger, context.Clock
        ];
        foreach (var capability in capabilities.Distinct(ReferenceEqualityComparer.Instance).Reverse())
        {
            if (capability is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            else if (capability is IDisposable disposable)
                disposable.Dispose();
        }
    }

    private sealed class PackagedContributionProvider(
        IMerdContributionProvider? inner,
        MerdPluginManifest manifest,
        string packagePath) : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
        {
            inner?.RegisterContributions(registry);
            foreach (var extension in manifest.EditorExtensions)
            {
                registry.AddEditorExtension(new MerdEditorExtensionContribution(
                    $"{manifest.Id}.{extension.Id}",
                    MerdPluginManifest.ResolveContainedPath(packagePath, extension.Script),
                    string.IsNullOrWhiteSpace(extension.Style)
                        ? null
                        : MerdPluginManifest.ResolveContainedPath(packagePath, extension.Style),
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
            if (string.Equals(name, "MERD", StringComparison.Ordinal)
                || name.StartsWith("MERD.", StringComparison.Ordinal)
                || name.StartsWith("Avalonia", StringComparison.Ordinal)
                || name.StartsWith("CommunityToolkit.", StringComparison.Ordinal))
            {
                var shared = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(assembly =>
                    string.Equals(assembly.GetName().Name, name, StringComparison.Ordinal));
                if (shared is not null) return shared;
                try { return AssemblyLoadContext.Default.LoadFromAssemblyName(assemblyName); }
                catch (FileNotFoundException) { /* Resolve from the package below. */ }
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

    private sealed record LoadedLifecycle(string PluginId, IMerdPluginLifecycle Lifecycle);

    private sealed record LoadedSdkLifecycle(string PluginId, IPluginLifecycle Lifecycle);

    private sealed record LoadedSdkContext(string PluginId, PluginContext Context);

    private sealed class UtcClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
