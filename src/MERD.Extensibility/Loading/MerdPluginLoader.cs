using System.Reflection;
using System.Runtime.Loader;
using System.Diagnostics;
using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Extensibility.Loading;

public sealed record MerdPluginSource(string Directory, MerdPluginOrigin Origin, bool CreateIfMissing = false);

public sealed record MerdPluginLifecycleOptions(
    TimeSpan InitializationTimeout,
    TimeSpan GlobalInitializationTimeout)
{
    public static MerdPluginLifecycleOptions Default { get; } = new(
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15));
}

public sealed class MerdPluginLoader : IAsyncDisposable
{
    private const int MaxPackagesPerSource = 1_000;
    private readonly List<PluginLoadContext> _contexts = [];
    private readonly List<LoadedSdkLifecycle> _sdkLifecycles = [];
    private readonly List<LoadedSdkContext> _sdkContexts = [];
    private readonly MerdVerifiedPluginCache _verifiedCache;
    private readonly MerdPluginLifecycleOptions _lifecycleOptions;
    private readonly CancellationTokenSource _shutdown = new();
    private Action<Exception, string>? _reportError;
    private bool _disposed;

    public MerdPluginLoader(
        string? verifiedCacheDirectory = null,
        IClock? clock = null,
        MerdPluginLifecycleOptions? lifecycleOptions = null)
    {
        var cacheDirectory = Path.GetFullPath(verifiedCacheDirectory ?? Path.Combine(
            Path.GetTempPath(),
            "MERD",
            "VerifiedPlugins",
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        _verifiedCache = new MerdVerifiedPluginCache(
            cacheDirectory,
            clock ?? new UtcClock(),
            (exception, operation) => _reportError?.Invoke(exception, operation));
        _lifecycleOptions = lifecycleOptions ?? MerdPluginLifecycleOptions.Default;
        if (_lifecycleOptions.InitializationTimeout <= TimeSpan.Zero
            || _lifecycleOptions.GlobalInitializationTimeout <= TimeSpan.Zero
            || _lifecycleOptions.InitializationTimeout == Timeout.InfiniteTimeSpan
            || _lifecycleOptions.GlobalInitializationTimeout == Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(lifecycleOptions), "Plug-in lifecycle timeouts must be finite and positive.");
        }
    }

    public async Task<MerdPluginCatalog> LoadAsync(
        IEnumerable<MerdPluginSource> sources,
        Version applicationVersion,
        MerdPluginRegistry registry,
        IMerdPluginSettingsStore settingsStore,
        Action<Exception, string>? reportError = null,
        Func<string, PluginContext>? pluginContextFactory = null,
        MerdPluginUiContributionCatalog? uiContributions = null,
        Func<string, string, PluginContext>? packagePluginContextFactory = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(applicationVersion);
        ArgumentNullException.ThrowIfNull(registry);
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
        var initializationBudget = new PluginInitializationBudget(_lifecycleOptions.GlobalInitializationTimeout);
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
                    manifest = MerdPluginManifestReader.Read(packagePath, source.Origin);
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
                        loadPath = _verifiedCache.Prepare(
                            packagePath,
                            manifest.Id,
                            trustedHash,
                            cancellationToken);
                        var verifiedManifest = MerdPluginManifestReader.Read(loadPath, source.Origin);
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
                        pluginContextFactory,
                        uiContributions,
                        packagePluginContextFactory,
                        initializationBudget,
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

    private async Task LoadPackageAsync(
        string packagePath,
        string catalogPackagePath,
        MerdPluginManifest manifest,
        MerdPluginOrigin origin,
        MerdPluginRegistry registry,
        Func<string, PluginContext>? pluginContextFactory,
        MerdPluginUiContributionCatalog? uiContributions,
        Func<string, string, PluginContext>? packagePluginContextFactory,
        PluginInitializationBudget initializationBudget,
        CancellationToken cancellationToken)
    {
        var assemblyPath = MerdPluginManifest.ResolveContainedPath(packagePath, manifest.EntryPoint.Assembly);
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException("Plug-in entry assembly is missing.", assemblyPath);
        }

        var context = new PluginLoadContext(assemblyPath);
        PluginContext? sdkContext = null;
        IPluginLifecycle? initializedLifecycle = null;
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
            if (instance is not IPluginContributionProvider
                && instance is not IPluginLifecycle
                && instance is not IPluginUiContributionProvider)
            {
                throw new InvalidDataException(
                    $"Plug-in entry point '{manifest.EntryPoint.Type}' does not implement a MERD capability contract.");
            }

            ValidateEntrypointCapabilities(instance, manifest);
            sdkContext = instance is IPluginContributionProvider or IPluginLifecycle or IPluginUiContributionProvider
                ? packagePluginContextFactory?.Invoke(manifest.Id, packagePath)
                    ?? pluginContextFactory?.Invoke(manifest.Id)
                : null;
            if (instance is IPluginContributionProvider or IPluginLifecycle or IPluginUiContributionProvider && sdkContext is null)
            {
                throw new InvalidDataException(
                    $"Plug-in '{manifest.Id}' requires the versioned PluginContext SDK.");
            }
            if (instance is IPluginUiContributionProvider uiProvider)
            {
                if (uiContributions is null)
                    throw new InvalidDataException($"Plugin '{manifest.Id}' exposes UI contributions but no UI catalog is available.");
                uiContributions.Register(manifest.Id, sdkContext!, uiProvider);
            }

            if (instance is IPluginLifecycle sdkLifecycle)
            {
                await InitializeLifecycleAsync(
                    manifest.Id,
                    sdkLifecycle,
                    sdkContext!,
                    initializationBudget,
                    cancellationToken).ConfigureAwait(false);
                initializedLifecycle = sdkLifecycle;
            }

            var contributionProvider = instance is IPluginContributionProvider sdkContributions
                ? new SdkContributionProviderAdapter(manifest.Id, sdkContext!, sdkContributions)
                : null;
            registry.Register(
                manifest.Metadata,
                origin,
                catalogPackagePath,
                manifest.Capabilities,
                new PackagedContributionProvider(contributionProvider, manifest, packagePath));

            if (uiContributions is not null)
            {
                var declaredPanelIds = registry.Panels
                    .Where(item => string.Equals(item.Owner.Id, manifest.Id, StringComparison.Ordinal))
                    .Select(item => item.Contribution.Id)
                    .ToHashSet(StringComparer.Ordinal);
                var providedPanelIds = uiContributions.GetPanelIds(manifest.Id).ToHashSet(StringComparer.Ordinal);
                if (!declaredPanelIds.SetEquals(providedPanelIds))
                {
                    throw new InvalidDataException(
                        $"Plug-in '{manifest.Id}' must provide exactly one UI provider for every declared panel.");
                }
            }

            if (initializedLifecycle is not null)
                _sdkLifecycles.Add(new LoadedSdkLifecycle(manifest.Id, initializedLifecycle));
            if (sdkContext is not null) _sdkContexts.Add(new LoadedSdkContext(manifest.Id, sdkContext));
            _contexts.Add(context);
        }
        catch
        {
            uiContributions?.RemovePlugin(manifest.Id);
            if (initializedLifecycle is not null)
                await ShutdownFailedLifecycleAsync(manifest.Id, initializedLifecycle).ConfigureAwait(false);
            if (sdkContext is not null) await DisposeSdkContextAsync(sdkContext).ConfigureAwait(false);
            context.Unload();
            throw;
        }
    }

    private async Task ShutdownFailedLifecycleAsync(string pluginId, IPluginLifecycle lifecycle)
    {
        try
        {
            using var cancellation = new CancellationTokenSource(_lifecycleOptions.InitializationTimeout);
            await lifecycle.ShutdownAsync(cancellation.Token)
                .AsTask()
                .WaitAsync(_lifecycleOptions.InitializationTimeout)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            _reportError?.Invoke(exception, $"roll back plug-in '{pluginId}' initialization");
        }
    }

    private async Task InitializeLifecycleAsync(
        string pluginId,
        IPluginLifecycle lifecycle,
        PluginContext context,
        PluginInitializationBudget budget,
        CancellationToken cancellationToken)
    {
        var timeout = budget.NextTimeout(_lifecycleOptions.InitializationTimeout, pluginId);
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _shutdown.Token,
            context.ShutdownToken);
        linkedCancellation.CancelAfter(timeout);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await lifecycle.InitializeAsync(context, linkedCancellation.Token)
                .AsTask()
                .WaitAsync(timeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            await linkedCancellation.CancelAsync().ConfigureAwait(false);
            throw new TimeoutException(
                $"Plug-in '{pluginId}' initialization exceeded {timeout.TotalSeconds:0.###} seconds.",
                exception);
        }
        catch (OperationCanceledException exception)
            when (!cancellationToken.IsCancellationRequested && !_shutdown.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Plug-in '{pluginId}' initialization exceeded {timeout.TotalSeconds:0.###} seconds.",
                exception);
        }
        finally
        {
            budget.Consume(stopwatch.Elapsed);
        }
    }

    private static void ValidateEntrypointCapabilities(object instance, MerdPluginManifest manifest)
    {
        if (instance is IPluginLifecycle
            && !manifest.Capabilities.Contains("lifecycle", StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                $"Plug-in '{manifest.Id}' has a lifecycle without declaring capability 'lifecycle'.");
        }
        if (instance is IPluginUiContributionProvider
            && !manifest.Capabilities.Contains("panels", StringComparer.Ordinal))
        {
            throw new InvalidDataException(
                $"Plug-in '{manifest.Id}' has UI contributions without declaring capability 'panels'.");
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
        await _shutdown.CancelAsync().ConfigureAwait(false);
        var stopwatch = Stopwatch.StartNew();
        var shutdownTimeout = TimeSpan.FromSeconds(10);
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
        foreach (var context in _contexts) context.Unload();
        _contexts.Clear();
        _shutdown.Dispose();
        GC.SuppressFinalize(this);
    }

    private static async ValueTask DisposeSdkContextAsync(PluginContext context)
    {
        object[] capabilities =
        [
            context.Documents, context.LazyDocuments!, context.Editor, context.Assets, context.Interactions,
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
                catch (FileNotFoundException) { }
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

    private sealed record LoadedSdkLifecycle(string PluginId, IPluginLifecycle Lifecycle);

    private sealed record LoadedSdkContext(string PluginId, PluginContext Context);

    private sealed class PluginInitializationBudget(TimeSpan maximum)
    {
        private TimeSpan _elapsed;

        public TimeSpan NextTimeout(TimeSpan perPlugin, string pluginId)
        {
            var remaining = maximum - _elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                throw new TimeoutException($"The global plug-in initialization budget expired before '{pluginId}'.");
            }
            return remaining < perPlugin ? remaining : perPlugin;
        }

        public void Consume(TimeSpan elapsed)
            => _elapsed += elapsed;
    }

    private sealed class UtcClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
