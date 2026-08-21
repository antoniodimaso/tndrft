using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Plugin.UI.Contracts;

namespace MERD.Avalonia.Docking;

public sealed partial class ToolPanelHost : UserControl
{
    private readonly List<HostedToolPanel> _panels = [];
    private string? _activePanelId;

    public ToolPanelHost()
    {
        InitializeComponent();
        IsVisible = false;
    }

    public event EventHandler<ToolPanelActionEventArgs>? ActionRequested;

    public IReadOnlyList<string> PanelIds => _panels.Select(panel => panel.Id).ToArray();
    public string? ActivePanelId => _activePanelId;

    public void AddPanel(string id, string title, Control content)
    {
        RemovePanel(id);
        _panels.Add(new HostedToolPanel(id, title, content));
        _activePanelId = id;
        RebuildTabs();
    }

    public Control? RemovePanel(string id)
    {
        var panel = _panels.FirstOrDefault(candidate => candidate.Id == id);
        if (panel is null)
        {
            return null;
        }

        _panels.Remove(panel);
        _activePanelId = _panels.LastOrDefault()?.Id;
        RebuildTabs();
        return panel.Content;
    }

    public void Activate(string id)
    {
        if (_panels.Any(panel => panel.Id == id))
        {
            _activePanelId = id;
            RebuildTabs();
        }
    }

    private void RebuildTabs()
    {
        TabStrip.Children.Clear();
        foreach (var panel in _panels)
        {
            var button = new Button
            {
                Content = panel.Title,
                Tag = panel.Id,
                Padding = new global::Avalonia.Thickness(8, 3),
                MinHeight = 24,
                Background = null,
                BorderThickness = new global::Avalonia.Thickness(0)
            };
            button.Classes.Add("tool-panel-tab");
            if (panel.Id == _activePanelId)
            {
                button.Classes.Add("active");
            }
            button.Click += OnTabClick;
            TabStrip.Children.Add(button);
        }

        var active = _panels.FirstOrDefault(panel => panel.Id == _activePanelId);
        SetDisplayedPanel(active?.Content);
        IsVisible = _panels.Count != 0;
    }

    private void SetDisplayedPanel(Control? content)
    {
        var current = PanelContent.Content as Control;
        if (ReferenceEquals(current, content))
        {
            return;
        }

        if (current is IPluginPanelVisibilityAware hidingAware)
        {
            hidingAware.OnPanelHiding();
        }

        PanelHeaderAction.Content = null;
        PanelContent.Content = null;
        PanelContent.Content = content;
        PanelHeaderAction.Content = content is IPluginPanelHeaderActionProvider actionProvider
            ? actionProvider.CreateHeaderAction()
            : null;

        if (content is IPluginPanelVisibilityAware shownAware)
        {
            shownAware.OnPanelShown();
        }
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            Activate(id);
        }
    }

    private void Raise(ToolPanelAction action)
    {
        if (_activePanelId is { } id)
        {
            ActionRequested?.Invoke(this, new ToolPanelActionEventArgs(id, action));
        }
    }

    private void OnDockLeft(object? sender, RoutedEventArgs e) => Raise(ToolPanelAction.DockLeft);
    private void OnDockTop(object? sender, RoutedEventArgs e) => Raise(ToolPanelAction.DockTop);
    private void OnDockBottom(object? sender, RoutedEventArgs e) => Raise(ToolPanelAction.DockBottom);
    private void OnDockRight(object? sender, RoutedEventArgs e) => Raise(ToolPanelAction.DockRight);
    private void OnFloat(object? sender, RoutedEventArgs e) => Raise(ToolPanelAction.Detach);
    private void OnClose(object? sender, RoutedEventArgs e) => Raise(ToolPanelAction.Close);

    private sealed record HostedToolPanel(string Id, string Title, Control Content);
}


public enum ToolPanelAction
{
    DockLeft,
    DockTop,
    DockRight,
    DockBottom,
    Detach,
    Close
}

public sealed class ToolPanelActionEventArgs(string panelId, ToolPanelAction action) : EventArgs
{
    public string PanelId { get; } = panelId;
    public ToolPanelAction Action { get; } = action;
}
