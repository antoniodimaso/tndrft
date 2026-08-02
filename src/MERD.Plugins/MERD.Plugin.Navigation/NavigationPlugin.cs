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
    IMerdPluginLifecycle
{
    private readonly Dictionary<Guid, bool> _expansion = [];
    private DocumentSession? _session;
    private DocumentStructureService? _structure;
    private IDocumentStateCoordinator? _stateCoordinator;
    private IMerdWorkspaceNavigator? _navigator;
    private IMessageService? _messages;
    private IErrorHandler? _errors;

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

    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        _session = services.GetRequiredService<DocumentSession>();
        _structure = services.GetRequiredService<DocumentStructureService>();
        _stateCoordinator = services.GetRequiredService<IDocumentStateCoordinator>();
        _navigator = services.GetRequiredService<IMerdWorkspaceNavigator>();
        _messages = services.GetRequiredService<IMessageService>();
        _errors = services.GetRequiredService<IErrorHandler>();
        _session.ProjectChanged += OnProjectChanged;
        _navigator.NavigationChanged += OnNavigationChanged;
        RebuildTree(_navigator.SelectedNodeId ?? _session.CurrentPageNodeId);
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
    {
        if (_session is not null) _session.ProjectChanged -= OnProjectChanged;
        if (_navigator is not null) _navigator.NavigationChanged -= OnNavigationChanged;
        return ValueTask.CompletedTask;
    }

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
        var title = await Messages.PromptAsync("Chapter name:", "New chapter");
        if (title is null) return;
        var node = Structure.AddChapter(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await Navigator.NavigateAsync(node.Id);
    }

    private async Task AddPageAsync()
    {
        var title = await Messages.PromptAsync("Page name:", "New page");
        if (title is null) return;
        var node = Structure.AddPage(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await Navigator.NavigateAsync(node.Id);
    }

    private async Task RenameSelectedAsync()
    {
        var node = SelectedNode;
        if (node is null) return;
        var title = await Messages.PromptAsync("New name:", node.Title);
        if (title is null || !Structure.Rename(node.Model, title)) return;
        node.RefreshTitleFromModel();
    }

    private async Task DeleteSelectedAsync()
    {
        var node = SelectedNode;
        if (node is null || !await Messages.ConfirmAsync($"Delete '{node.Title}' and all of its contents?")) return;
        if (!Structure.Delete(node.Model))
        {
            await Messages.ShowInfoAsync("The last page cannot be deleted.");
            return;
        }
        var pageId = Session.Project.Document.FindFirstPage()?.Id;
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
        PruneExpansion();
        RootNodes.Clear();
        for (var index = 0; index < Session.Project.Document.Nodes.Count; index++)
        {
            var node = Session.Project.Document.Nodes[index];
            RootNodes.Add(new DocumentNodeViewModel(
                node,
                isLastSibling: index == Session.Project.Document.Nodes.Count - 1,
                expansionStates: _expansion));
        }
        SelectedNode = Find(selectedId);
    }

    private void CaptureExpansion()
    {
        foreach (var node in RootNodes.SelectMany(root => root.Traverse()).Where(node => node.IsContainer))
        {
            _expansion[node.Id] = node.IsExpanded;
        }
    }

    private void PruneExpansion()
    {
        var valid = Session.Project.Document.Traverse()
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
