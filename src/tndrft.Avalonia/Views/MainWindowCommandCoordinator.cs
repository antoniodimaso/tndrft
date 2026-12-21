using Avalonia.Controls;
using Avalonia.Threading;
using tndrft.Avalonia.Docking;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Loading;
using tndrft.Extensibility.Registry;
using tndrft.UI.Contracts;

namespace tndrft.Avalonia.Views;


internal sealed class MainWindowCommandCoordinator : IDisposable
{
    private readonly Window _owner;
    private readonly WorkspacePanelManager _toolPanels;
    private readonly PluginUiCoordinator _pluginUi;
    private readonly IToolPanelService _toolPanelRequests;
    private readonly IPluginCatalog _pluginCatalog;
    private readonly IErrorHandler _errors;
    private readonly IMessageService _messages;
    private bool _disposed;

    public MainWindowCommandCoordinator(
        Window owner,
        WorkspacePanelManager toolPanels,
        PluginUiCoordinator pluginUi,
        IToolPanelService toolPanelRequests,
        IPluginCatalog pluginCatalog,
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

    private void OnToolPanelRequested(object? sender, ToolPanelRequestedEventArgs e)
    {
        void Show() => _toolPanels.Show(e.PanelId);
        if (Dispatcher.UIThread.CheckAccess()) Show();
        else Dispatcher.UIThread.Post(Show);
    }

    private void OnToolPanelLayoutChanged(object? sender, EventArgs e)
        => _pluginUi.UpdatePanelMenuHeaders();
}
