namespace tndrft.Extensibility.Contracts;

public interface IWorkspaceNavigator
{
    Guid? SelectedNodeId { get; }
    bool IsPageSelected { get; }
    event EventHandler<WorkspaceNavigationChangedEventArgs>? NavigationChanged;
    Task NavigateAsync(Guid? nodeId, CancellationToken cancellationToken = default);

    Task OpenPageAsync(
        Guid? nodeId,
        bool openInNewTab,
        CancellationToken cancellationToken = default)
        => NavigateAsync(nodeId, cancellationToken);
}

public sealed class WorkspacePageOpenRequestedEventArgs(
    Guid pageNodeId,
    bool openInNewTab) : EventArgs
{
    public Guid PageNodeId { get; } = pageNodeId;
    public bool OpenInNewTab { get; } = openInNewTab;
}

public sealed class WorkspaceNavigationChangedEventArgs(
    Guid? nodeId,
    string? title,
    bool isPage) : EventArgs
{
    public Guid? NodeId { get; } = nodeId;
    public string? Title { get; } = title;
    public bool IsPage { get; } = isPage;
}
