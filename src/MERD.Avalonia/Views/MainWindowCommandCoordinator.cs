using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Avalonia.Docking;
using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.UI.Contracts;

namespace MERD.Avalonia.Views;

/// <summary>Owns window-level commands and tool-panel request wiring.</summary>
internal sealed class MainWindowCommandCoordinator : IDisposable
{
    private readonly Window _owner;
    private readonly ToolPanelManager _toolPanels;
    private readonly PluginUiCoordinator _pluginUi;
    private readonly IMerdToolPanelService _toolPanelRequests;
    private readonly IMerdPluginCatalog _pluginCatalog;
    private readonly IErrorHandler _errors;
    private readonly IMessageService _messages;
    private bool _disposed;

    public MainWindowCommandCoordinator(
        Window owner,
        ToolPanelManager toolPanels,
        PluginUiCoordinator pluginUi,
        IMerdToolPanelService toolPanelRequests,
        IMerdPluginCatalog pluginCatalog,
        IErrorHandler errors,
        IMessageService messages)
    {
        _owner = owner;
        _toolPanels = toolPanels;
        _pluginUi = pluginUi;
        _toolPanelRequests = toolPanelRequests;
        _pluginCatalog = pluginCatalog;
        _errors = errors;
        _messages = messages;
        _toolPanelRequests.PanelRequested += OnToolPanelRequested;
        _toolPanels.LayoutChanged += OnToolPanelLayoutChanged;
    }

    public void ResetPanelLayout()
        => _toolPanels.ResetLayout();

    public void Exit()
        => _owner.Close();

    public async Task OpenPluginsListAsync()
    {
        var window = new PluginsWindow(_pluginCatalog, _errors, _messages);
        await window.ShowDialog(_owner);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _toolPanelRequests.PanelRequested -= OnToolPanelRequested;
        _toolPanels.LayoutChanged -= OnToolPanelLayoutChanged;
        _pluginCatalog.Dispose();
    }

    private void OnToolPanelRequested(object? sender, MerdToolPanelRequestedEventArgs e)
    {
        void Show() => _toolPanels.Show(e.PanelId);
        if (Dispatcher.UIThread.CheckAccess()) Show();
        else Dispatcher.UIThread.Post(Show);
    }

    private void OnToolPanelLayoutChanged(object? sender, EventArgs e)
        => _pluginUi.UpdatePanelMenuHeaders();
}
