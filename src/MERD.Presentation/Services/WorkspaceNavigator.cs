using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Presentation.Services;

public sealed class WorkspaceNavigator : IMerdWorkspaceNavigator, IDisposable
{
    private readonly DocumentSession _session;
    private readonly IPageEditorGateway _editor;
    private readonly IDocumentStateCoordinator _stateCoordinator;
    private readonly SemaphoreSlim _navigationGate = new(1, 1);
    private long _latestRequest;
    private bool _disposed;

    public WorkspaceNavigator(
        DocumentSession session,
        IPageEditorGateway editor,
        IDocumentStateCoordinator stateCoordinator)
    {
        _session = session;
        _editor = editor;
        _stateCoordinator = stateCoordinator;
        _session.ProjectChanged += OnProjectChanged;
        _session.StructureChanged += OnStructureChanged;
    }

    public Guid? SelectedNodeId { get; private set; }
    public bool IsPageSelected { get; private set; }

    public event EventHandler<MerdWorkspaceNavigationChangedEventArgs>? NavigationChanged;
    public event EventHandler<MerdWorkspacePageOpenRequestedEventArgs>? PageOpenRequested;

    public async Task OpenPageAsync(
        Guid? nodeId,
        bool openInNewTab,
        CancellationToken cancellationToken = default)
    {
        if (openInNewTab && nodeId is { } pageNodeId)
        {
            PageOpenRequested?.Invoke(
                this,
                new MerdWorkspacePageOpenRequestedEventArgs(pageNodeId, true));
        }
        await NavigateAsync(nodeId, cancellationToken).ConfigureAwait(true);
    }

    public async Task NavigateAsync(Guid? nodeId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var request = Interlocked.Increment(ref _latestRequest);
        await _navigationGate.WaitAsync(cancellationToken).ConfigureAwait(true);

        try
        {
            if (request != Volatile.Read(ref _latestRequest) || nodeId == SelectedNodeId)
            {
                return;
            }

            if (_editor.SynchronizationState != EditorSynchronizationState.Clean)
            {
                await _stateCoordinator.FlushAsync(cancellationToken).ConfigureAwait(true);
            }
            if (request != Volatile.Read(ref _latestRequest))
            {
                return;
            }
            var snapshot = _session.Snapshot;
            var node = nodeId is { } id && _session.Index.TryGetNode(id, out var indexedNode)
                ? indexedNode : null;
            SelectedNodeId = node?.Id;
            IsPageSelected = node?.IsPage == true;

            var pageNodeId = node is { IsPage: true } ? node.Id : (Guid?)null;
            var page = pageNodeId is { } selectedPageNodeId
                ? _session.LoadPageContent(selectedPageNodeId)
                : null;
            if (page is not null)
            {
                _session.SelectPage(pageNodeId!.Value);
                _editor.ShowPage(page, snapshot);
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
            _navigationGate.Release();
        }
    }

    private void OnProjectChanged(object? sender, EventArgs e)
    {
        SelectedNodeId = null;
        IsPageSelected = false;
        _editor.Clear();
        NavigationChanged?.Invoke(this, new MerdWorkspaceNavigationChangedEventArgs(null, null, false));
    }

    private void OnStructureChanged(object? sender, EventArgs e)
    {
        if (SelectedNodeId is not { } selectedNodeId
            || _session.Index.TryGetNode(selectedNodeId, out _))
        {
            return;
        }




        Interlocked.Increment(ref _latestRequest);
        SelectedNodeId = null;
        IsPageSelected = false;
        _editor.Clear();
        NavigationChanged?.Invoke(this, new MerdWorkspaceNavigationChangedEventArgs(null, null, false));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.ProjectChanged -= OnProjectChanged;
        _session.StructureChanged -= OnStructureChanged;
        _navigationGate.Dispose();
        GC.SuppressFinalize(this);
    }
}
