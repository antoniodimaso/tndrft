using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Plugin.UI.Contracts;

namespace MERD.Avalonia.Docking;

public sealed partial class FloatingToolPanelWindow : Window
{
    public FloatingToolPanelWindow()
    {
        InitializeComponent();
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
    }

    public FloatingToolPanelWindow(string panelId, string title, Control content)
        : this()
    {
        PanelId = panelId;
        Title = title;
        PanelContent.Content = content;
        PanelHeaderAction.Content = content is IPluginPanelHeaderActionProvider actionProvider
            ? actionProvider.CreateHeaderAction()
            : null;
    }

    public string PanelId { get; } = string.Empty;
    public bool AllowManagerClose { get; set; }

    public event EventHandler<ToolPanelActionEventArgs>? ActionRequested;
    public event EventHandler? UserClosing;

    public void DetachContent()
    {
        if (PanelContent.Content is IPluginPanelVisibilityAware visibilityAware)
        {
            visibilityAware.OnPanelHiding();
        }

        PanelContent.Content = null;
        PanelHeaderAction.Content = null;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (PanelContent.Content is IPluginPanelVisibilityAware visibilityAware)
        {
            visibilityAware.OnPanelShown();
        }
    }

    private void OnDockLeft(object? sender, RoutedEventArgs e)
        => ActionRequested?.Invoke(this, new ToolPanelActionEventArgs(PanelId, ToolPanelAction.DockLeft));

    private void OnDockTop(object? sender, RoutedEventArgs e)
        => ActionRequested?.Invoke(this, new ToolPanelActionEventArgs(PanelId, ToolPanelAction.DockTop));

    private void OnDockBottom(object? sender, RoutedEventArgs e)
        => ActionRequested?.Invoke(this, new ToolPanelActionEventArgs(PanelId, ToolPanelAction.DockBottom));

    private void OnDockRight(object? sender, RoutedEventArgs e)
        => ActionRequested?.Invoke(this, new ToolPanelActionEventArgs(PanelId, ToolPanelAction.DockRight));

    private void OnClosePanel(object? sender, RoutedEventArgs e)
        => ActionRequested?.Invoke(this, new ToolPanelActionEventArgs(PanelId, ToolPanelAction.Close));

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (AllowManagerClose)
        {
            return;
        }

        e.Cancel = true;
        UserClosing?.Invoke(this, EventArgs.Empty);
    }
}
