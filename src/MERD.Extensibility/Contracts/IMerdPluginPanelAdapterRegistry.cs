using MERD.Plugin.SDK;

namespace MERD.Extensibility.Contracts;

/// <summary>Host-owned UI adapters for SDK-only panel declarations.</summary>
public interface IMerdPluginPanelAdapterRegistry
{
    MerdPluginPanelInstance CreatePanel(string pluginId, string panelId, PluginContext context);
}

public sealed class MerdPluginPanelInstance(
    object view,
    object? viewModel,
    IDisposable lifetime) : IDisposable
{
    private bool _disposed;
    public object View { get; } = view ?? throw new ArgumentNullException(nameof(view));
    public object? ViewModel { get; } = viewModel;
    public IDisposable Lifetime { get; } = lifetime ?? throw new ArgumentNullException(nameof(lifetime));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Lifetime.Dispose();
    }
}
