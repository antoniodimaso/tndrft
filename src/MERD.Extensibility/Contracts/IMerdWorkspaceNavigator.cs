namespace MERD.Extensibility.Contracts;





public interface IMerdWorkspaceNavigator
{
    Guid? SelectedNodeId { get; }
    bool IsPageSelected { get; }
    event EventHandler<MerdWorkspaceNavigationChangedEventArgs>? NavigationChanged;

    Task NavigateAsync(Guid? nodeId, CancellationToken cancellationToken = default);
}

public sealed class MerdWorkspaceNavigationChangedEventArgs(
    Guid? nodeId,
    string? title,
    bool isPage) : EventArgs
{
    public Guid? NodeId { get; } = nodeId;
    public string? Title { get; } = title;
    public bool IsPage { get; } = isPage;
}
