using Avalonia.Controls;
using MERD.Plugin.SDK;

namespace MERD.Plugin.UI.Contracts;

/// <summary>Optional UI entry point implemented by plugins that expose native panels.</summary>
public interface IPluginUiContributionProvider
{
    void RegisterUiContributions(IPluginUiContributionRegistry registry);
}

public interface IPluginUiContributionRegistry
{
    void AddPanel(PluginPanelProviderContribution contribution);
}

/// <summary>Optional provider for a control displayed in the host-owned panel header.</summary>
public interface IPluginPanelHeaderActionProvider
{
    Control CreateHeaderAction();
}

/// <summary>
/// Allows a native plugin view to preserve platform controls while MERD moves the panel
/// between docked, floating and hidden hosts.
/// </summary>
public interface IPluginPanelReparentingAware
{
    IDisposable BeginReparenting();
}

/// <summary>Receives panel visibility transitions without exposing host docking types.</summary>
public interface IPluginPanelVisibilityAware
{
    void OnPanelHiding();
    void OnPanelShown();
}

/// <summary>Host-owned catalog for UI providers discovered from plugin packages.</summary>
public sealed class MerdPluginUiContributionCatalog : IPluginUiContributionRegistry
{
    private readonly Dictionary<(string PluginId, string PanelId), (PluginPanelProviderContribution Contribution, PluginContext Context)> _panels = [];
    private readonly Dictionary<string, PluginContext> _pendingContexts = new(StringComparer.Ordinal);

    public void AddPanel(PluginPanelProviderContribution contribution)
        => throw new InvalidOperationException("UI providers must be registered through Register(pluginId, context, provider).");

    public void Register(string pluginId, PluginContext context, IPluginUiContributionProvider provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(provider);
        _pendingContexts[pluginId] = context;
        try
        {
            provider.RegisterUiContributions(new ScopedRegistry(this, pluginId));
        }
        finally
        {
            _pendingContexts.Remove(pluginId);
        }
    }

    public bool TryCreatePanel(string pluginId, string panelId, out MerdPluginPanelInstance? panel)
    {
        if (_panels.TryGetValue((pluginId, panelId), out var registration))
        {
            panel = registration.Contribution.CreatePanel(registration.Context);
            return true;
        }

        panel = null;
        return false;
    }

    public bool HasProvider(string pluginId, string panelId)
        => _panels.ContainsKey((pluginId, panelId));

    public IReadOnlyCollection<string> GetPanelIds(string pluginId)
        => _panels.Keys
            .Where(key => string.Equals(key.PluginId, pluginId, StringComparison.Ordinal))
            .Select(key => key.PanelId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

    public void RemovePlugin(string pluginId)
    {
        foreach (var key in _panels.Keys
                     .Where(key => string.Equals(key.PluginId, pluginId, StringComparison.Ordinal))
                     .ToArray())
        {
            _panels.Remove(key);
        }
    }

    private sealed class ScopedRegistry(
        MerdPluginUiContributionCatalog owner,
        string pluginId) : IPluginUiContributionRegistry
    {
        public void AddPanel(PluginPanelProviderContribution contribution)
        {
            ArgumentNullException.ThrowIfNull(contribution);
            if (string.IsNullOrWhiteSpace(contribution.PanelId)
                || contribution.PanelId.Contains(':', StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Plugin '{pluginId}' declared an invalid UI panel identifier.");
            }
            ArgumentNullException.ThrowIfNull(contribution.CreatePanel);
            if (!owner._panels.TryAdd(
                    (pluginId, contribution.PanelId),
                    (contribution, owner._pendingContexts[pluginId])))
            {
                throw new InvalidOperationException(
                    $"Plugin '{pluginId}' declared duplicate UI provider '{contribution.PanelId}'.");
            }
        }
    }
}

/// <summary>Factory for the native view corresponding to an SDK panel contribution.</summary>
public sealed record PluginPanelProviderContribution(
    string PanelId,
    Func<PluginContext, MerdPluginPanelInstance> CreatePanel);

/// <summary>Native panel instance owned by a plugin and hosted by MERD.</summary>
public sealed class MerdPluginPanelInstance : IDisposable
{
    private bool _disposed;

    public MerdPluginPanelInstance(Control view, object? viewModel, IDisposable lifetime)
    {
        View = view ?? throw new ArgumentNullException(nameof(view));
        ViewModel = viewModel;
        Lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
    }

    public Control View { get; }
    public object? ViewModel { get; }
    public IDisposable Lifetime { get; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Lifetime.Dispose();
    }
}
