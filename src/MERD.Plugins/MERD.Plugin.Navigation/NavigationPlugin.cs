using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.Navigation.ViewModels;
using MERD.Plugin.Navigation.Views;

namespace MERD.Plugin.Navigation;

public sealed partial class NavigationPlugin : ObservableObject,
    IMerdContributionProvider,
    IMerdServiceContributor,
    IMerdPluginLifecycle,
    IDisposable
{
    private readonly Dictionary<Guid, bool> _expansion = [];
    private readonly Dictionary<Guid, HashSet<Guid>> _collapsedByDocument = [];
    private DocumentSession? _session;
    private DocumentStructureService? _structure;
    private IDocumentStateCoordinator? _stateCoordinator;
    private IMerdWorkspaceNavigator? _navigator;
    private IMessageService? _messages;
    private IErrorHandler? _errors;
    private NavigationExpansionStore? _expansionStore;
    private Guid _activeDocumentId;

    public NavigationPlugin()
    {
        AddChapterCommand = new AsyncRelayCommand(() => RunAsync(AddChapterAsync, "create a chapter"));
        AddPageCommand = new AsyncRelayCommand(() => RunAsync(AddPageAsync, "create a page"));
        RenameNodeCommand = new AsyncRelayCommand(
            () => RunAsync(RenameSelectedAsync, "rename an item"),
            () => SelectedNode is not null);
        DeleteNodeCommand = new AsyncRelayCommand(
            () => RunAsync(DeleteSelectedAsync, "delete an item"),
            () => SelectedNode is not null);
    }

    public ObservableCollection<DocumentNodeViewModel> RootNodes { get; } = [];
    public IAsyncRelayCommand AddChapterCommand { get; }
    public IAsyncRelayCommand AddPageCommand { get; }
    public IAsyncRelayCommand RenameNodeCommand { get; }
    public IAsyncRelayCommand DeleteNodeCommand { get; }

    [ObservableProperty]
    private DocumentNodeViewModel? _selectedNode;

    public void RegisterServices(IMerdPluginServiceRegistry services)
        => services.AddSingleton(this);

    public void RegisterContributions(IMerdPluginRegistry registry)
        => registry.AddPanel(new MerdPanelContribution(
            "navigator", "Navigation", MerdPanelPlacement.Left, 260,
            services => new DocumentNavigatorView(
                services.GetRequiredService<NavigationPlugin>(),
                services.GetRequiredService<IErrorHandler>()),
            100));

    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        _session = services.GetRequiredService<DocumentSession>();
        _structure = services.GetRequiredService<DocumentStructureService>();
        _stateCoordinator = services.GetRequiredService<IDocumentStateCoordinator>();
        _navigator = services.GetRequiredService<IMerdWorkspaceNavigator>();
        _messages = services.GetRequiredService<IMessageService>();
        _errors = services.GetRequiredService<IErrorHandler>();
        _expansionStore = new NavigationExpansionStore(services.GetRequiredService<IAppPaths>());
        try
        {
            foreach (var item in await _expansionStore.LoadAsync(cancellationToken))
                _collapsedByDocument[item.Key] = item.Value;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            _errors.Report(exception, "load navigation state", notifyUser: false);
        }
        _session.ProjectChanged += OnProjectChanged;
        _navigator.NavigationChanged += OnNavigationChanged;
        RebuildTree(_navigator.SelectedNodeId ?? _session.CurrentPageNodeId);
        return;
    }

    public async ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
    {
        if (_session is not null) _session.ProjectChanged -= OnProjectChanged;
        if (_navigator is not null) _navigator.NavigationChanged -= OnNavigationChanged;
        CaptureExpansion();
        await PersistExpansionAsync(cancellationToken);
        _expansionStore?.Dispose();
        _expansionStore = null;
        return;
    }

    public void Dispose() => _expansionStore?.Dispose();

    public Task NavigateAsync(DocumentNodeViewModel? target)
        => Navigator.NavigateAsync(target?.Id);

    public bool CanMoveNode(
        DocumentNodeViewModel source,
        DocumentNodeViewModel? target,
        DocumentNodeMovePlacement placement)
        => Structure.CanMove(source.Model, target?.Model, placement);

    public async Task MoveNodeAsync(
        DocumentNodeViewModel source,
        DocumentNodeViewModel? target,
        DocumentNodeMovePlacement placement)
    {
        await StateCoordinator.FlushAsync();
        var selectedId = SelectedNode?.Id;
        if (!Structure.Move(source.Model, target?.Model, placement)) return;
        RebuildTree(selectedId);
        await Navigator.NavigateAsync(selectedId);
    }

    private Task RunAsync(Func<Task> action, string operation)
        => Errors.RunAsync(operation, action);

    private async Task AddChapterAsync()
    {
        var title = await Messages.PromptAsync("Chapter name", "New chapter");
        if (title is null) return;
        var node = Structure.AddChapter(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await Navigator.NavigateAsync(node.Id);
    }

    private async Task AddPageAsync()
    {
        var title = await Messages.PromptAsync("Page name", "New page");
        if (title is null) return;
        var node = Structure.AddPage(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await Navigator.NavigateAsync(node.Id);
    }

    private async Task RenameSelectedAsync()
    {
        var node = SelectedNode;
        if (node is null) return;
        var title = await Messages.PromptAsync("Name", node.Title);
        if (title is null || !Structure.Rename(node.Model, title)) return;
        node.RefreshTitleFromModel();
    }

    private async Task DeleteSelectedAsync()
    {
        var node = SelectedNode;
        if (node is null || !await Messages.ConfirmAsync($"Delete '{node.Title}' and its contents?")) return;
        if (!Structure.Delete(node.Model))
        {
            await Messages.ShowInfoAsync("The last page cannot be deleted.");
            return;
        }
        var pageId = Session.Snapshot.Project.Document.FindFirstPage()?.Id;
        RebuildTree(pageId);
        await Navigator.NavigateAsync(pageId);
    }

    private void OnProjectChanged(object? sender, EventArgs e)
        => RebuildTree(Session.CurrentPageNodeId);

    private void OnNavigationChanged(object? sender, MerdWorkspaceNavigationChangedEventArgs e)
        => SelectedNode = Find(e.NodeId);

    private void RebuildTree(Guid? selectedId)
    {
        CaptureExpansion();
        var project = Session.Snapshot.Project;
        _activeDocumentId = project.Document.Id;
        _expansion.Clear();
        if (_collapsedByDocument.TryGetValue(_activeDocumentId, out var collapsed))
        {
            foreach (var id in collapsed) _expansion[id] = false;
        }
        PruneExpansion();
        UnsubscribeExpansion();
        RootNodes.Clear();
        for (var index = 0; index < project.Document.Nodes.Length; index++)
        {
            var node = project.Document.Nodes[index];
            RootNodes.Add(new DocumentNodeViewModel(
                node,
                isLastSibling: index == project.Document.Nodes.Length - 1,
                expansionStates: _expansion));
        }
        SubscribeExpansion();
        SelectedNode = Find(selectedId);
    }

    private void CaptureExpansion()
    {
        if (_activeDocumentId == Guid.Empty) return;
        var collapsed = _collapsedByDocument.TryGetValue(_activeDocumentId, out var existing)
            ? existing
            : _collapsedByDocument[_activeDocumentId] = [];
        foreach (var node in RootNodes.SelectMany(root => root.Traverse()).Where(node => node.IsContainer))
        {
            _expansion[node.Id] = node.IsExpanded;
            if (node.IsExpanded) collapsed.Remove(node.Id);
            else collapsed.Add(node.Id);
        }
        _ = PersistExpansionAsync();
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
        if (sender is not DocumentNodeViewModel node || _activeDocumentId == Guid.Empty) return;
        _expansion[node.Id] = isExpanded;
        var collapsed = _collapsedByDocument.TryGetValue(_activeDocumentId, out var existing)
            ? existing
            : _collapsedByDocument[_activeDocumentId] = [];
        if (isExpanded) collapsed.Remove(node.Id);
        else collapsed.Add(node.Id);
        _ = PersistExpansionAsync();
    }

    private async Task PersistExpansionAsync(CancellationToken cancellationToken = default)
    {
        if (_expansionStore is null) return;
        try
        {
            var snapshot = _collapsedByDocument.ToDictionary(
                item => item.Key,
                item => item.Value.ToHashSet());
            await _expansionStore.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            _errors?.Report(exception, "save navigation state", notifyUser: false);
        }
    }

    private void PruneExpansion()
    {
        var valid = Session.Snapshot.Project.Document.Traverse()
            .Where(node => node.IsContainer)
            .Select(node => node.Id)
            .ToHashSet();
        foreach (var stale in _expansion.Keys.Where(id => !valid.Contains(id)).ToArray())
        {
            _expansion.Remove(stale);
        }
    }

    private DocumentNodeViewModel? Find(Guid? id)
        => id is null
            ? null
            : RootNodes.SelectMany(root => root.Traverse()).FirstOrDefault(node => node.Id == id.Value);

    partial void OnSelectedNodeChanged(DocumentNodeViewModel? value)
    {
        RenameNodeCommand.NotifyCanExecuteChanged();
        DeleteNodeCommand.NotifyCanExecuteChanged();
    }

    private DocumentSession Session => _session ?? throw NotInitialized();
    private DocumentStructureService Structure => _structure ?? throw NotInitialized();
    private IDocumentStateCoordinator StateCoordinator => _stateCoordinator ?? throw NotInitialized();
    private IMerdWorkspaceNavigator Navigator => _navigator ?? throw NotInitialized();
    private IMessageService Messages => _messages ?? throw NotInitialized();
    private IErrorHandler Errors => _errors ?? throw NotInitialized();
    private static InvalidOperationException NotInitialized()
        => new("Navigation plug-in has not been initialized.");
}
