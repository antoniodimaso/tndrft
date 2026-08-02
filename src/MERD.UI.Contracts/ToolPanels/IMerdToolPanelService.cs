namespace MERD.UI.Contracts;

public interface IMerdToolPanelService
{
    event EventHandler<MerdToolPanelRequestedEventArgs>? PanelRequested;
    void Show(string panelId);
}

public sealed class MerdToolPanelService : IMerdToolPanelService
{
    public event EventHandler<MerdToolPanelRequestedEventArgs>? PanelRequested;

    public void Show(string panelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        PanelRequested?.Invoke(this, new MerdToolPanelRequestedEventArgs(panelId));
    }
}

public sealed class MerdToolPanelRequestedEventArgs(string panelId) : EventArgs
{
    public string PanelId { get; } = panelId;
}
