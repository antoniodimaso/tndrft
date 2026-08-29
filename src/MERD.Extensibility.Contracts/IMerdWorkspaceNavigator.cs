namespace MERD.Extensibility.Contracts;

public interface IMerdWorkspaceNavigator
{
    Guid? SelectedNodeId { get; }
    bool IsPageSelected { get; }
    event EventHandler<MerdWorkspaceNavigationChangedEventArgs>? NavigationChanged;
    Task NavigateAsync(Guid? nodeId, CancellationToken cancellationToken = default);

    Task OpenPageAsync(
        Guid? nodeId,
        bool openInNewTab,
        CancellationToken cancellationToken = default)
        => NavigateAsync(nodeId, cancellationToken);
}

public sealed class MerdWorkspacePageOpenRequestedEventArgs(
    Guid pageNodeId,
    bool openInNewTab) : EventArgs
{
    public Guid PageNodeId { get; } = pageNodeId;
    public bool OpenInNewTab { get; } = openInNewTab;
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
