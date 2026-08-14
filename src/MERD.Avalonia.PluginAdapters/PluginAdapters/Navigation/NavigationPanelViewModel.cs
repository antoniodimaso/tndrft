using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Avalonia.PluginAdapters.PluginAdapters;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Domain.Documents;
using MERD.Extensibility.Contracts;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.PluginAdapters.Navigation;

internal sealed partial class NavigationPanelViewModel : ObservableObject, IDisposable
{
    private const string ExpansionSettingsKey = "collapsed-nodes-v1";
    private readonly PluginContext _context;
    private readonly DocumentSession _session;
    private readonly DocumentStructureService _structure;
    private readonly IDocumentStateCoordinator _stateCoordinator;
    private readonly IMerdWorkspaceNavigator _navigator;
    private readonly IErrorHandler _errors;
    private readonly PluginPanelStateWriter _stateWriter;
    private readonly Dictionary<Guid, bool> _expansion = [];
    private readonly Dictionary<Guid, HashSet<Guid>> _collapsedByDocument = [];
    private Guid _activeDocumentId;
    private bool _disposed;

    public NavigationPanelViewModel(
        PluginContext context,
        DocumentSession session,
        DocumentStructureService structure,
        IDocumentStateCoordinator stateCoordinator,
        IMerdWorkspaceNavigator navigator,
        IErrorHandler errors)
    {
        _context = context;
        _session = session;
        _structure = structure;
        _stateCoordinator = stateCoordinator;
        _navigator = navigator;
        _errors = errors;
        _stateWriter = new PluginPanelStateWriter(
            context.Settings, context.Logger, ExpansionSettingsKey, context.ShutdownToken);
        AddChapterCommand = new AsyncRelayCommand(() => RunAsync(AddChapterAsync, "create a chapter"));
        AddPageCommand = new AsyncRelayCommand(() => RunAsync(AddPageAsync, "create a page"));
        RenameNodeCommand = new AsyncRelayCommand(
            () => RunAsync(RenameSelectedAsync, "rename an item"), () => SelectedNode is not null);
        DeleteNodeCommand = new AsyncRelayCommand(
            () => RunAsync(DeleteSelectedAsync, "delete an item"), () => SelectedNode is not null);
        _session.ProjectChanged += OnProjectChanged;
        _session.StructureChanged += OnStructureChanged;
        _navigator.NavigationChanged += OnNavigationChanged;
        RebuildTree(_navigator.SelectedNodeId ?? _session.CurrentPageNodeId);
        _ = LoadExpansionAsync();
    }

    public ObservableCollection<NavigationNodeViewModel> RootNodes { get; } = [];
    public IAsyncRelayCommand AddChapterCommand { get; }
    public IAsyncRelayCommand AddPageCommand { get; }
    public IAsyncRelayCommand RenameNodeCommand { get; }
    public IAsyncRelayCommand DeleteNodeCommand { get; }

    [ObservableProperty] private NavigationNodeViewModel? _selectedNode;

    public Task NavigateAsync(NavigationNodeViewModel? target) => _navigator.NavigateAsync(target?.Id);

    public bool CanMoveNode(
        NavigationNodeViewModel source,
        NavigationNodeViewModel? target,
        DocumentNodeMovePlacement placement)
        => _structure.CanMove(source.Model, target?.Model, placement);

    public async Task MoveNodeAsync(
        NavigationNodeViewModel source,
        NavigationNodeViewModel? target,
        DocumentNodeMovePlacement placement)
    {
        await _stateCoordinator.FlushAsync();
        var selectedId = SelectedNode?.Id;
        if (!_structure.Move(source.Model, target?.Model, placement)) return;
        RebuildTree(selectedId);
        await _navigator.NavigateAsync(selectedId);
    }

    private Task RunAsync(Func<Task> action, string operation) => _errors.RunAsync(operation, action);

    private async Task AddChapterAsync()
    {
        var title = await _context.Interactions.PromptAsync(new PluginPromptRequest("Chapter name", "New chapter"));
        if (title is null) return;
        var node = _structure.AddChapter(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await _navigator.NavigateAsync(node.Id);
    }

    private async Task AddPageAsync()
    {
        var title = await _context.Interactions.PromptAsync(new PluginPromptRequest("Page name", "New page"));
        if (title is null) return;
        var node = _structure.AddPage(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await _navigator.NavigateAsync(node.Id);
    }

    private async Task RenameSelectedAsync()
    {
        var node = SelectedNode;
        if (node is null) return;
        var title = await _context.Interactions.PromptAsync(new PluginPromptRequest("Name", node.Title));
        if (title is null || !_structure.Rename(node.Model, title)) return;
        RebuildTree(node.Id);
    }

    private async Task DeleteSelectedAsync()
    {
        var node = SelectedNode;
        if (node is null || !await _context.Interactions.ConfirmAsync($"Delete '{node.Title}' and its contents?")) return;
        await _stateCoordinator.FlushAsync(_context.ShutdownToken);
        if (!_structure.Delete(node.Model))
        {
            await _context.Interactions.ShowInfoAsync("The last page cannot be deleted.");
            return;
        }
        var pageId = _session.Snapshot.FindFirstPage()?.Id;
        RebuildTree(pageId);
        await _navigator.NavigateAsync(pageId);
    }

    private async Task LoadExpansionAsync()
    {
        try
        {
            var json = await _context.Settings.GetAsync(ExpansionSettingsKey);
            if (string.IsNullOrWhiteSpace(json) || _disposed) return;
            var stored = JsonSerializer.Deserialize<Dictionary<Guid, Guid[]>>(json) ?? [];
            foreach (var item in stored.Where(item => item.Key != Guid.Empty).Take(100))
                _collapsedByDocument[item.Key] = item.Value.Where(id => id != Guid.Empty).Take(10_000).ToHashSet();
            RebuildTree(SelectedNode?.Id ?? _session.CurrentPageNodeId, captureExpansion: false);
        }
        catch (Exception exception) { _context.Logger.LogError(exception, "load navigation state"); }
    }

    private void SchedulePersistedExpansion()
    {
        var stored = _collapsedByDocument
            .Where(item => item.Key != Guid.Empty && item.Value.Count > 0)
            .OrderBy(item => item.Key).Take(100)
            .ToDictionary(item => item.Key, item => item.Value.Order().Take(10_000).ToArray());
        _stateWriter.Schedule(JsonSerializer.Serialize(stored));
    }

    private void OnProjectChanged(object? sender, EventArgs e) => RebuildTree(_session.CurrentPageNodeId);
    private void OnStructureChanged(object? sender, EventArgs e)
    {
        var selectedId = _navigator.SelectedNodeId ?? _session.CurrentPageNodeId;
        if (selectedId is not { } id || !_session.Index.TryGetNode(id, out _))
            selectedId = _session.Snapshot.FindFirstPage()?.Id;
        RebuildTree(selectedId);
    }
    private void OnNavigationChanged(object? sender, MerdWorkspaceNavigationChangedEventArgs e) => SelectedNode = Find(e.NodeId);

    private void RebuildTree(Guid? selectedId, bool captureExpansion = true)
    {
        if (captureExpansion) CaptureExpansion();
        var snapshot = _session.Snapshot;
        _activeDocumentId = snapshot.DocumentId;
        _expansion.Clear();
        if (_collapsedByDocument.TryGetValue(_activeDocumentId, out var collapsed))
            foreach (var id in collapsed) _expansion[id] = false;
        var valid = snapshot.Document.Traverse().Where(node => node.IsContainer).Select(node => node.Id).ToHashSet();
        foreach (var stale in _expansion.Keys.Where(id => !valid.Contains(id)).ToArray()) _expansion.Remove(stale);
        UnsubscribeExpansion();
        RootNodes.Clear();
        for (var index = 0; index < snapshot.Document.Nodes.Length; index++)
            RootNodes.Add(new NavigationNodeViewModel(
                snapshot.Document.Nodes[index], null, index == snapshot.Document.Nodes.Length - 1, _expansion));
        SubscribeExpansion();
        SelectedNode = Find(selectedId);
    }

    private void CaptureExpansion()
    {
        if (_activeDocumentId == Guid.Empty) return;
        var collapsed = _collapsedByDocument.TryGetValue(_activeDocumentId, out var existing)
            ? existing : _collapsedByDocument[_activeDocumentId] = [];
        foreach (var node in RootNodes.SelectMany(root => root.Traverse()).Where(node => node.IsContainer))
        {
            _expansion[node.Id] = node.IsExpanded;
            if (node.IsExpanded) collapsed.Remove(node.Id); else collapsed.Add(node.Id);
        }
    }

    private void SubscribeExpansion()
    {
        foreach (var node in RootNodes.SelectMany(root => root.Traverse()).Where(node => node.IsContainer))
            node.ExpansionChanged += OnExpansionChanged;
    }

    private void UnsubscribeExpansion()
    {
        foreach (var node in RootNodes.SelectMany(root => root.Traverse()).Where(node => node.IsContainer))
            node.ExpansionChanged -= OnExpansionChanged;
    }

    private void OnExpansionChanged(object? sender, bool isExpanded)
    {
        if (sender is not NavigationNodeViewModel node || _activeDocumentId == Guid.Empty) return;
        var collapsed = _collapsedByDocument.TryGetValue(_activeDocumentId, out var existing)
            ? existing : _collapsedByDocument[_activeDocumentId] = [];
        if (isExpanded) collapsed.Remove(node.Id); else collapsed.Add(node.Id);
        SchedulePersistedExpansion();
    }

    private NavigationNodeViewModel? Find(Guid? id) => id is null ? null
        : RootNodes.SelectMany(root => root.Traverse()).FirstOrDefault(node => node.Id == id.Value);

    partial void OnSelectedNodeChanged(NavigationNodeViewModel? value)
    {
        RenameNodeCommand.NotifyCanExecuteChanged();
        DeleteNodeCommand.NotifyCanExecuteChanged();
    }

    public async Task FlushStateAsync(CancellationToken cancellationToken = default)
    {
        CaptureExpansion();
        SchedulePersistedExpansion();
        await _stateWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.ProjectChanged -= OnProjectChanged;
        _session.StructureChanged -= OnStructureChanged;
        _navigator.NavigationChanged -= OnNavigationChanged;
        UnsubscribeExpansion();
        CaptureExpansion();
    }
}

internal sealed partial class NavigationNodeViewModel : ObservableObject
{
    public NavigationNodeViewModel(
        DocumentNode model,
        NavigationNodeViewModel? parent = null,
        bool isLastSibling = true,
        Dictionary<Guid, bool>? expansionStates = null)
    {
        Model = model;
        Parent = parent;
        IsLastSibling = isLastSibling;
        HasNextSibling = !isLastSibling;
        if (expansionStates?.TryGetValue(model.Id, out var expanded) == true) _isExpanded = expanded;
        Children = new ObservableCollection<NavigationNodeViewModel>(model.Children.Select((child, index) =>
            new NavigationNodeViewModel(child, this, index == model.Children.Length - 1, expansionStates)));
    }

    public DocumentNode Model { get; }
    public NavigationNodeViewModel? Parent { get; }
    public ObservableCollection<NavigationNodeViewModel> Children { get; }
    public Guid Id => Model.Id;
    public bool IsPage => Model.IsPage;
    public bool IsContainer => Model.IsContainer;
    public bool IsLastSibling { get; }
    public bool HasNextSibling { get; }
    public string Title => Model.Title;
    [ObservableProperty] private bool _isExpanded = true;
    public event EventHandler<bool>? ExpansionChanged;
    partial void OnIsExpandedChanged(bool value) => ExpansionChanged?.Invoke(this, value);
    public IEnumerable<NavigationNodeViewModel> Traverse()
    {
        yield return this;
        foreach (var child in Children)
        foreach (var descendant in child.Traverse()) yield return descendant;
    }
}
