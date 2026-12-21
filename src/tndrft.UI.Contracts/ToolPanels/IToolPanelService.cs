namespace tndrft.UI.Contracts;

public interface IToolPanelService
{
    event EventHandler<ToolPanelRequestedEventArgs>? PanelRequested;
    void Show(string panelId);
}

public sealed class ToolPanelService : IToolPanelService
{
    public event EventHandler<ToolPanelRequestedEventArgs>? PanelRequested;

    public void Show(string panelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        PanelRequested?.Invoke(this, new ToolPanelRequestedEventArgs(panelId));
    }
}

public sealed class ToolPanelRequestedEventArgs(string panelId) : EventArgs
{
    public string PanelId { get; } = panelId;
}
