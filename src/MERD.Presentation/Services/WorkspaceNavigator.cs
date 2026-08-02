using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Presentation.Services;

public sealed class WorkspaceNavigator : IMerdWorkspaceNavigator
{
    private readonly DocumentSession _session;
    private readonly IPageEditorGateway _editor;
    private readonly IDocumentStateCoordinator _stateCoordinator;
    private bool _navigating;

    public WorkspaceNavigator(
        DocumentSession session,
        IPageEditorGateway editor,
        IDocumentStateCoordinator stateCoordinator)
    {
        _session = session;
        _editor = editor;
        _stateCoordinator = stateCoordinator;
        _session.ProjectChanged += OnProjectChanged;
    }

    public Guid? SelectedNodeId { get; private set; }
    public bool IsPageSelected { get; private set; }

    public event EventHandler<MerdWorkspaceNavigationChangedEventArgs>? NavigationChanged;

    public async Task NavigateAsync(Guid? nodeId, CancellationToken cancellationToken = default)
    {
        if (_navigating || nodeId == SelectedNodeId) return;

        _navigating = true;
        try
        {
            await _stateCoordinator.FlushAsync(cancellationToken);
            var node = nodeId is { } id ? _session.Project.Document.FindNode(id) : null;
            SelectedNodeId = node?.Id;
            IsPageSelected = node?.IsPage == true;

            if (node?.Page is { } page)
            {
                _session.CurrentPageNodeId = node.Id;
                _editor.ShowPage(page, _session.Project);
                _editor.Focus();
            }
            else
            {
                _editor.Clear();
            }

            NavigationChanged?.Invoke(this,
                new MerdWorkspaceNavigationChangedEventArgs(SelectedNodeId, node?.Title, IsPageSelected));
        }
        finally
        {
            _navigating = false;
        }
    }

    private void OnProjectChanged(object? sender, EventArgs e)
    {
        SelectedNodeId = null;
        IsPageSelected = false;
        _editor.Clear();
        NavigationChanged?.Invoke(this, new MerdWorkspaceNavigationChangedEventArgs(null, null, false));
    }
}
