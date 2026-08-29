using MERD.Application.Services;
using MERD.Avalonia.Docking;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Services;

namespace MERD.Avalonia.Views;

internal sealed class PageTabController : IDisposable
{
    private readonly DocumentSession _session;
    private readonly WorkspaceNavigator _navigator;
    private readonly PageTabWorkspace _view;
    private readonly WorkspacePageTabsStore _tabStore = new();
    private readonly List<PageTabItem> _tabs = [];
    private Guid? _documentId;
    private bool _disposed;

    public PageTabController(
        DocumentSession session,
        WorkspaceNavigator navigator,
        PageTabWorkspace view)
    {
        _session = session;
        _navigator = navigator;
        _view = view;
        _documentId = session.Snapshot.DocumentId;
        _navigator.NavigationChanged += OnNavigationChanged;
        _navigator.PageOpenRequested += OnPageOpenRequested;
        _session.ProjectChanged += OnProjectChanged;
        _session.StructureChanged += OnStructureChanged;
        _view.TabActivated += OnTabActivated;
        _view.TabClosed += OnTabClosed;
        _view.TabReordered += OnTabReordered;
        LoadSavedTabs();
        Refresh();
    }

    private void OnPageOpenRequested(object? sender, MerdWorkspacePageOpenRequestedEventArgs e)
    {
        EnsureTab(e.PageNodeId);
        Render();
    }

    private void OnNavigationChanged(object? sender, MerdWorkspaceNavigationChangedEventArgs e)
    {
        if (e.IsPage && e.NodeId is { } pageNodeId)
        {
            EnsureTab(pageNodeId);
        }
        Render(e.IsPage ? e.NodeId : null);
        SaveTabs();
    }

    private async void OnTabActivated(object? sender, PageTabActivatedEventArgs e)
        => await _navigator.NavigateAsync(e.PageNodeId).ConfigureAwait(true);

    private async void OnTabClosed(object? sender, PageTabClosedEventArgs e)
    {
        var closedIndex = _tabs.FindIndex(tab => tab.PageNodeId == e.PageNodeId);
        if (closedIndex < 0) return;
        var wasActive = _navigator.SelectedNodeId == e.PageNodeId;
        _tabs.RemoveAt(closedIndex);
        if (!wasActive)
        {
            Render();
            SaveTabs();
            return;
        }

        var replacement = _tabs.Count == 0
            ? (Guid?)null
            : _tabs[Math.Min(closedIndex, _tabs.Count - 1)].PageNodeId;
        await _navigator.NavigateAsync(replacement).ConfigureAwait(true);
        Render(replacement);
        SaveTabs();
    }

    private void OnTabReordered(object? sender, PageTabReorderedEventArgs e)
    {
        Render();
        SaveTabs();
    }

    private async void OnProjectChanged(object? sender, EventArgs e)
    {
        SaveTabs();
        _tabs.Clear();
        _documentId = _session.Snapshot.DocumentId;
        Render();
        var activePageId = LoadSavedTabs();
        Render(activePageId);
        if (activePageId is { } pageId)
        {
            await _navigator.NavigateAsync(pageId).ConfigureAwait(true);
        }
    }

    private void OnStructureChanged(object? sender, EventArgs e)
    {
        Refresh();
        SaveTabs();
    }

    private void Refresh()
    {
        _documentId = _session.Snapshot.DocumentId;
        var validPages = _session.Snapshot.Document.Traverse()
            .Where(node => node.IsPage)
            .Select(node => node.Id)
            .ToHashSet();
        _tabs.RemoveAll(tab => tab.PageNodeId is not { } pageNodeId || !validPages.Contains(pageNodeId));
        if (_navigator.SelectedNodeId is { } selectedPageId && _navigator.IsPageSelected)
        {
            EnsureTab(selectedPageId);
        }
        Render(_navigator.IsPageSelected ? _navigator.SelectedNodeId : null);
    }

    private Guid? LoadSavedTabs()
    {
        if (_documentId is not { } documentId) return null;
        var saved = _tabStore.Load(documentId);
        if (saved is null) return null;
        foreach (var pageNodeId in saved.PageNodeIds)
        {
            EnsureTab(pageNodeId);
        }
        return saved.ActivePageNodeId is { } activePageId
            && _tabs.Any(tab => tab.PageNodeId == activePageId)
            ? activePageId
            : null;
    }

    private void SaveTabs()
    {
        if (_documentId is not { } documentId) return;
        _tabStore.Save(
            documentId,
            _tabs
                .Where(tab => tab.PageNodeId is not null)
                .Select(tab => tab.PageNodeId!.Value),
            _navigator.IsPageSelected ? _navigator.SelectedNodeId : null);
    }

    public async Task ActivateRelativeAsync(int offset)
    {
        var navigable = _tabs.Where(tab => !tab.IsEmpty && tab.PageNodeId is not null).ToList();
        if (navigable.Count < 2) return;
        var currentIndex = navigable.FindIndex(tab => tab.PageNodeId == _navigator.SelectedNodeId);
        if (currentIndex < 0) currentIndex = 0;
        var targetIndex = (currentIndex + offset) % navigable.Count;
        if (targetIndex < 0) targetIndex += navigable.Count;
        await _navigator.NavigateAsync(navigable[targetIndex].PageNodeId).ConfigureAwait(true);
    }

    public async Task CloseActiveAsync()
    {
        if (_navigator.SelectedNodeId is not { } activePageId) return;
        OnTabClosed(this, new PageTabClosedEventArgs(activePageId));
        await Task.CompletedTask;
    }

    private void EnsureTab(Guid pageNodeId)
    {
        if (_session.Index.TryGetNode(pageNodeId, out var node) && node?.IsPage == true)
        {
            var title = string.IsNullOrWhiteSpace(node.Title) ? "Untitled page" : node.Title;
            var index = _tabs.FindIndex(tab => tab.PageNodeId == pageNodeId);
            var item = new PageTabItem(
                _session.Snapshot.DocumentId,
                pageNodeId,
                title,
                false,
                _session.IsDirty);
            if (index >= 0) _tabs[index] = item;
            else _tabs.Add(item);
        }
    }

    private void Render(Guid? activePageNodeId = null)
    {
        var active = activePageNodeId ?? _navigator.SelectedNodeId;
        var rendered = _tabs
            .Select(tab => tab with
            {
                IsActive = tab.PageNodeId == active,
                IsDirty = tab.PageNodeId == active && _session.IsDirty
            })
            .ToList();
        if (rendered.Count == 0)
        {
            rendered.Add(new PageTabItem(_documentId, null, "No page", false, false, true));
        }
        _view.SetTabs(rendered);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _navigator.NavigationChanged -= OnNavigationChanged;
        _navigator.PageOpenRequested -= OnPageOpenRequested;
        _session.ProjectChanged -= OnProjectChanged;
        _session.StructureChanged -= OnStructureChanged;
        _view.TabActivated -= OnTabActivated;
        _view.TabClosed -= OnTabClosed;
        _view.TabReordered -= OnTabReordered;
        SaveTabs();
    }
}
