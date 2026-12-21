using System.Collections.Immutable;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Contracts;

namespace tndrft.Avalonia.Docking;

public sealed class ToolbarLayoutCoordinator : IDisposable
{
    private readonly WorkspaceToolbarPanel _toolbar;
    private readonly IToolbarLayoutStore _store;
    private readonly IPluginCatalog _plugins;
    private readonly IMessageService _messages;
    private readonly IErrorHandler _errors;
    private IReadOnlyList<string> _lastPersistedOrder = [];
    private Task _pendingSave = Task.CompletedTask;
    private bool _suppressOrderChange;
    private bool _initialized;
    private bool _disposed;

    public ToolbarLayoutCoordinator(
        WorkspaceToolbarPanel toolbar,
        IToolbarLayoutStore store,
        IPluginCatalog plugins,
        IMessageService messages,
        IErrorHandler errors)
    {
        _toolbar = toolbar ?? throw new ArgumentNullException(nameof(toolbar));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _plugins = plugins ?? throw new ArgumentNullException(nameof(plugins));
        _messages = messages ?? throw new ArgumentNullException(nameof(messages));
        _errors = errors ?? throw new ArgumentNullException(nameof(errors));
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized) throw new InvalidOperationException("Toolbar layout is already initialized.");

        ToolbarLayoutState? stored;
        try
        {
            stored = await _store.LoadAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (ToolbarLayoutPersistenceException)
        {
            var reset = await _messages.ConfirmAsync(
                "The saved Toolbar layout is corrupt or unreadable. Archive it and reset the Toolbar?",
                "Reset Toolbar").ConfigureAwait(true);
            if (!reset) throw;

            _toolbar.ResetOrder();
            var defaultState = CreateState(_toolbar.OrderedGroupIds);
            await _store.ArchiveAndSaveAsync(defaultState, cancellationToken).ConfigureAwait(true);
            stored = defaultState;
        }

        var reconciled = stored is null
            ? _toolbar.OrderedGroupIds
            : Reconcile(stored.GroupOrder, _toolbar.OrderedGroupIds, _plugins.Entries);
        _toolbar.ApplyPreferredOrder(reconciled);
        _lastPersistedOrder = reconciled.ToArray();
        if (stored is not null && !stored.GroupOrder.SequenceEqual(reconciled, StringComparer.Ordinal))
            await _store.SaveAsync(CreateState(reconciled), cancellationToken).ConfigureAwait(true);

        _toolbar.OrderChanged += OnOrderChanged;
        _initialized = true;
    }

    public async ValueTask ResetAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized) throw new InvalidOperationException("Toolbar layout is not initialized.");
        await _pendingSave.ConfigureAwait(true);
        var previousOrder = _lastPersistedOrder;
        _toolbar.IsReorderingEnabled = false;
        _suppressOrderChange = true;
        try
        {
            _toolbar.ResetOrder();
            var defaultOrder = _toolbar.OrderedGroupIds;
            await _store.ArchiveAndSaveAsync(CreateState(defaultOrder)).ConfigureAwait(true);
            _lastPersistedOrder = defaultOrder.ToArray();
        }
        catch (ToolbarLayoutPersistenceException exception)
        {
            _toolbar.ApplyPreferredOrder(previousOrder);
            _errors.Report(exception, "reset Toolbar layout");
        }
        finally
        {
            _suppressOrderChange = false;
            _toolbar.IsReorderingEnabled = true;
        }
    }

    public Task FlushAsync(CancellationToken cancellationToken = default)
        => _pendingSave.WaitAsync(cancellationToken);

    private void OnOrderChanged(object? sender, ToolbarOrderChangedEventArgs args)
    {
        if (_suppressOrderChange || _disposed) return;
        _pendingSave = PersistOrderAsync(args);
    }

    private async Task PersistOrderAsync(ToolbarOrderChangedEventArgs args)
    {
        _toolbar.IsReorderingEnabled = false;
        try
        {
            await _store.SaveAsync(CreateState(args.NewOrder)).ConfigureAwait(true);
            _lastPersistedOrder = args.NewOrder.ToArray();
        }
        catch (ToolbarLayoutPersistenceException exception)
        {
            _toolbar.ApplyPreferredOrder(_lastPersistedOrder);
            _errors.Report(exception, "save Toolbar layout");
        }
        finally
        {
            if (!_disposed) _toolbar.IsReorderingEnabled = true;
        }
    }

    internal static IReadOnlyList<string> Reconcile(
        IReadOnlyList<string> storedOrder,
        IReadOnlyList<string> activeGroupIds,
        IReadOnlyList<PluginCatalogEntry> installedPlugins)
    {
        ArgumentNullException.ThrowIfNull(storedOrder);
        ArgumentNullException.ThrowIfNull(activeGroupIds);
        ArgumentNullException.ThrowIfNull(installedPlugins);
        var active = activeGroupIds.ToHashSet(StringComparer.Ordinal);
        var pluginPrefixes = installedPlugins
            .Select(plugin => plugin.Metadata.Id + ".")
            .ToArray();
        var result = storedOrder
            .Where(id => active.Contains(id)
                || pluginPrefixes.Any(prefix => id.StartsWith(prefix, StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        result.AddRange(activeGroupIds.Where(id => !result.Contains(id, StringComparer.Ordinal)));
        return result;
    }

    private static ToolbarLayoutState CreateState(IEnumerable<string> order)
        => new(ToolbarLayoutState.CurrentSchemaVersion, order.ToImmutableArray());

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _toolbar.OrderChanged -= OnOrderChanged;
        _store.Dispose();
        GC.SuppressFinalize(this);
    }
}
