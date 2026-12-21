using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;

namespace tndrft.Presentation.Services;

public sealed class WorkspaceNavigator : IWorkspaceNavigator, IDisposable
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

    public event EventHandler<WorkspaceNavigationChangedEventArgs>? NavigationChanged;
    public event EventHandler<WorkspacePageOpenRequestedEventArgs>? PageOpenRequested;

    public async Task OpenPageAsync(
        Guid? nodeId,
        bool openInNewTab,
        CancellationToken cancellationToken = default)
    {
        if (openInNewTab && nodeId is { } pageNodeId)
        {
            PageOpenRequested?.Invoke(
                this,
                new WorkspacePageOpenRequestedEventArgs(pageNodeId, true));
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

            if (_editor.SynchronizationState == EditorSynchronizationState.Pending)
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
            var pageNodeId = node is { IsPage: true } ? node.Id : (Guid?)null;
            var page = pageNodeId is { } selectedPageNodeId
                ? await _session.LoadPageContentAsync(selectedPageNodeId, cancellationToken).ConfigureAwait(true)
                : null;
            if (page is not null)
            {
                var selection = await _session.SelectPageAsync(pageNodeId!.Value, cancellationToken).ConfigureAwait(true);
                if (!selection.Succeeded)
                    throw new InvalidOperationException(selection.Error ?? "The workspace page could not be selected.");
                SelectedNodeId = node?.Id;
                IsPageSelected = true;
                _editor.ShowPage(page, snapshot);
                _editor.Focus();
            }
            else
            {
                SelectedNodeId = node?.Id;
                IsPageSelected = false;
                _editor.Clear();
            }

            NavigationChanged?.Invoke(this,
                new WorkspaceNavigationChangedEventArgs(SelectedNodeId, node?.Title, IsPageSelected));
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
        NavigationChanged?.Invoke(this, new WorkspaceNavigationChangedEventArgs(null, null, false));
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
        NavigationChanged?.Invoke(this, new WorkspaceNavigationChangedEventArgs(null, null, false));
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
