using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Domain.Documents;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.Dictionary.ViewModels;
using MERD.Plugin.Dictionary.Views;
using MERD.UI.Contracts;

namespace MERD.Plugin.Dictionary;

public sealed partial class DictionaryPlugin : ObservableObject,
    IMerdContributionProvider,
    IMerdServiceContributor,
    IMerdPluginLifecycle,
    IDisposable
{
    private const string PluginId = "antoniodim.merd.dictionary";
    private const string CommandId = PluginId + ".insert";
    private readonly Dictionary<Guid, IReadOnlyList<EditorDefinitionSnapshot>> _liveDefinitions = [];
    private readonly Dictionary<string, bool> _groupExpansion = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly Dictionary<Guid, HashSet<string>> _collapsedGroupsByDocument = [];
    private DictionaryEntryViewModel[] _entries = [];
    private string? _lastEditorSignature;
    private DocumentSession? _session;
    private IMerdEditorPluginChannel? _editor;
    private IMerdWorkspaceNavigator? _navigator;
    private IMerdToolPanelService? _toolPanels;
    private IMessageService? _messages;
    private IErrorHandler? _errors;
    private DictionaryExpansionStore? _expansionStore;
    private Guid _activeDocumentId;

    public DictionaryPlugin()
    {
        SelectEntryCommand = new RelayCommand<DictionaryEntryViewModel>(SelectEntry);
        OpenSourceCommand = new AsyncRelayCommand(OpenSourceAsync, () => SelectedEntry is not null);
    }

    public ObservableCollection<DictionaryLetterGroupViewModel> Groups { get; } = [];
    public IRelayCommand<DictionaryEntryViewModel> SelectEntryCommand { get; }
    public IAsyncRelayCommand OpenSourceCommand { get; }

    [ObservableProperty] private DictionaryEntryViewModel? _selectedEntry;
    [ObservableProperty] private string _searchText = string.Empty;

    public bool HasEntries => _entries.Length != 0;
    public bool HasMatches => Groups.Count != 0;
    public bool HasSelection => SelectedEntry is not null;
    public string EntryCountLabel => _entries.Length == 1 ? "1 entry" : $"{_entries.Length} entries";
    public string EmptyMessage => HasEntries
        ? "No matches."
        : "Add entries from Insert.";

    public void RegisterServices(IMerdPluginServiceRegistry services)
        => services.AddSingleton(this);

    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution(
            CommandId, "Dictionary Entry", InsertDefinitionAsync,
            services => services.GetRequiredService<IMerdEditorHost>().IsPageSelected, 100));
        registry.AddMenuItem(new MerdMenuItemContribution(
            PluginId + ".menu.insert", MerdMenuSlots.Insert, "_Dictionary Entry…", CommandId, 100, "Ctrl+Alt+D"));
        registry.AddToolbarItem(new MerdToolbarItemContribution(
            PluginId + ".toolbar.insert", MerdToolbarGroups.Insert, CommandId,
            "New dictionary entry", 100, "avares://MERD.Plugin.Dictionary/Assets/dictionary.png"));
        registry.AddPanel(new MerdPanelContribution(
            "dictionary", "Dictionary", MerdPanelPlacement.Right, 320,
            services => new DictionaryView(services.GetRequiredService<DictionaryPlugin>()), 200));
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            PluginId + ".definition", "definition", 1, "definitionBlock",
            ToEditorNodeWithContext: DefinitionContentAdapter.ToEditor,
            FromEditorNodeWithContext: DefinitionContentAdapter.FromEditor));
    }

    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        _session = services.GetRequiredService<DocumentSession>();
        _editor = services.GetRequiredService<IMerdEditorPluginChannel>();
        _navigator = services.GetRequiredService<IMerdWorkspaceNavigator>();
        _toolPanels = services.GetRequiredService<IMerdToolPanelService>();
        _messages = services.GetRequiredService<IMessageService>();
        _errors = services.GetRequiredService<IErrorHandler>();
        _expansionStore = new DictionaryExpansionStore(services.GetRequiredService<IAppPaths>());
        try
        {
            foreach (var item in await _expansionStore.LoadAsync(cancellationToken))
                _collapsedGroupsByDocument[item.Key] = item.Value;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            _errors.Report(exception, "load dictionary state", notifyUser: false);
        }
        _session.ProjectChanged += OnProjectChanged;
        _session.StructureChanged += OnStructureChanged;
        _editor.MessageReceived += OnEditorMessage;
        _navigator.NavigationChanged += OnNavigationChanged;
        Reset();
        return;
    }

    public async ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
    {
        if (_session is not null)
        {
            _session.ProjectChanged -= OnProjectChanged;
            _session.StructureChanged -= OnStructureChanged;
        }
        if (_editor is not null) _editor.MessageReceived -= OnEditorMessage;
        if (_navigator is not null) _navigator.NavigationChanged -= OnNavigationChanged;
        CaptureGroupExpansion();
        await PersistExpansionAsync(cancellationToken);
        _expansionStore?.Dispose();
        _expansionStore = null;
        return;
    }

    public void Dispose() => _expansionStore?.Dispose();

    private static async ValueTask InsertDefinitionAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<IDocumentStateCoordinator>().FlushAsync(cancellationToken);
        var messages = services.GetRequiredService<IMessageService>();
        var rawTerm = await messages.PromptAsync("Term", string.Empty, "New entry");
        if (rawTerm is null) return;

        var term = DictionaryContentIndex.NormalizeDisplayTerm(rawTerm);
        if (term.Length == 0)
        {
            await messages.ShowInfoAsync("Enter a term.");
            return;
        }
        if (term.Length > DictionaryContentIndex.MaxTermLength)
        {
            await messages.ShowInfoAsync($"Terms are limited to {DictionaryContentIndex.MaxTermLength} characters.");
            return;
        }

        var document = services.GetRequiredService<DocumentSession>().Snapshot.Project.Document;
        var normalized = DictionaryContentIndex.NormalizeKey(term);
        var duplicate = DictionaryContentIndex.Build(document)
            .FirstOrDefault(item => DictionaryContentIndex.NormalizeKey(item.Term) == normalized);
        if (duplicate is not null)
        {
            await messages.ShowInfoAsync($"“{duplicate.Term}” already exists.");
            return;
        }

        services.GetRequiredService<IMerdEditorHost>().InsertContent(
            new JsonObject
            {
                ["type"] = "definitionBlock",
                ["attrs"] = new JsonObject
                {
                    ["blockId"] = Guid.NewGuid().ToString("D"),
                    ["term"] = term
                },
                ["content"] = new JsonArray(new JsonObject { ["type"] = "paragraph" })
            },
            placement: MerdEditorInsertionPlacement.TopLevelAfterSelection);
    }

    private void OnProjectChanged(object? sender, EventArgs e) => Reset();
    private void OnStructureChanged(object? sender, EventArgs e) => Refresh();
    private void OnNavigationChanged(object? sender, MerdWorkspaceNavigationChangedEventArgs e) => PublishEditorEntries(force: true);

    private void OnEditorMessage(object? sender, MerdEditorPluginMessageEventArgs e)
    {
        if (!string.Equals(e.PluginId, PluginId, StringComparison.Ordinal) || e.Payload is not JsonObject payload) return;
        if (string.Equals(e.MessageType, "entryActivated", StringComparison.Ordinal))
        {
            if (Guid.TryParse(payload["blockId"]?.GetValue<string>(), out var blockId)) Activate(blockId);
            return;
        }
        if (!string.Equals(e.MessageType, "definitionsChanged", StringComparison.Ordinal)
            || !Guid.TryParse(payload["pageId"]?.GetValue<string>(), out var pageId)) return;

        var definitions = (payload["definitions"] as JsonArray)?.OfType<JsonObject>()
            .Select(item => ParseDefinition(item))
            .Where(item => item is not null)
            .Select(item => item!)
            .ToArray() ?? [];
        if (_liveDefinitions.TryGetValue(pageId, out var current) && current.SequenceEqual(definitions)) return;
        _liveDefinitions[pageId] = definitions;
        Refresh();
    }

    private static EditorDefinitionSnapshot? ParseDefinition(JsonObject item)
    {
        if (!Guid.TryParse(item["blockId"]?.GetValue<string>(), out var id)) return null;
        var term = item["term"]?.GetValue<string>()?.Trim() ?? string.Empty;
        return term.Length == 0
            ? null
            : new EditorDefinitionSnapshot(
                id,
                term,
                item["content"]?.GetValue<string>()?.Trim() ?? string.Empty);
    }

    private void Activate(Guid blockId)
    {
        var entry = _entries.FirstOrDefault(candidate => candidate.BlockId == blockId);
        if (entry is null) return;
        SelectEntry(entry);
        ToolPanels.Show("dictionary");
    }

    private void SelectEntry(DictionaryEntryViewModel? entry)
    {
        if (entry is not null) SelectedEntry = entry;
    }

    private async Task OpenSourceAsync()
    {
        var entry = SelectedEntry;
        if (entry is null) return;
        if (Session.Snapshot.Project.Document.FindNode(entry.PageNodeId) is null)
        {
            await Messages.ShowInfoAsync("The source page no longer exists.");
            return;
        }
        await Navigator.NavigateAsync(entry.PageNodeId);
        Editor.Send(PluginId, "focusDefinition",
            new JsonObject { ["blockId"] = entry.BlockId.ToString("D") });
    }

    private void Reset()
    {
        CaptureGroupExpansion();
        _activeDocumentId = Session.Snapshot.DocumentId;
        _groupExpansion.Clear();
        if (_collapsedGroupsByDocument.TryGetValue(_activeDocumentId, out var collapsed))
        {
            foreach (var letter in collapsed) _groupExpansion[letter] = false;
        }
        _liveDefinitions.Clear();
        _lastEditorSignature = null;
        SelectedEntry = null;
        Refresh();
    }

    private void Refresh()
    {
        var selectedId = SelectedEntry?.BlockId;
        _entries = BuildEntries();
        SelectedEntry = selectedId is null
            ? null
            : _entries.FirstOrDefault(entry => entry.BlockId == selectedId.Value);
        RebuildGroups();
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(EntryCountLabel));
        OnPropertyChanged(nameof(EmptyMessage));
        OpenSourceCommand.NotifyCanExecuteChanged();
        PublishEditorEntries();
    }

    private DictionaryEntryViewModel[] BuildEntries()
    {
        var result = new List<DictionaryEntryViewModel>();
        var order = 0;
        var pages = Session.Snapshot.Project.Document.Traverse()
            .Where(node => node.IsPage && node.Page is not null)
            .ToArray();
        var validPageContentIds = pages.Select(node => node.Page!.Id).ToHashSet();
        foreach (var stale in _liveDefinitions.Keys.Where(id => !validPageContentIds.Contains(id)).ToArray())
            _liveDefinitions.Remove(stale);

        foreach (var pageNode in pages)
        {
            var page = pageNode.Page!;
            var persisted = DictionaryContentIndex.EnumerateDefinitions(page.Blocks)
                .Select(definition => new EditorDefinitionSnapshot(
                    definition.Id, definition.Term, definition.PlainText))
                .ToDictionary(definition => definition.BlockId);
            if (_liveDefinitions.TryGetValue(pageNode.Page.Id, out var live))
            {
                foreach (var definition in live)
                    persisted[definition.BlockId] = definition;
            }
            var definitions = persisted.Values.ToArray();
            foreach (var definition in definitions)
            {
                var term = DictionaryContentIndex.NormalizeDisplayTerm(definition.Term);
                if (term.Length == 0) continue;
                result.Add(new DictionaryEntryViewModel(
                    definition.BlockId,
                    term,
                    definition.Content.Trim(),
                    pageNode.Id,
                    pageNode.Title,
                    order++));
            }
        }
        return result
            .OrderBy(entry => entry.Term, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.DocumentOrder)
            .ToArray();
    }

    private void RebuildGroups()
    {
        CaptureGroupExpansion();
        UnsubscribeGroupExpansion();
        var search = SearchText.Trim();
        var visible = search.Length == 0
            ? _entries
            : _entries.Where(entry =>
                entry.Term.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || entry.DefinitionText.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Groups.Clear();
        foreach (var group in visible.GroupBy(entry => entry.GroupKey)
                     .OrderBy(group => group.Key == "#" ? 1 : 0)
                     .ThenBy(group => group.Key, StringComparer.CurrentCulture))
        {
            var viewModel = new DictionaryLetterGroupViewModel(
                group.Key,
                group.OrderBy(entry => entry.Term, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(entry => entry.DocumentOrder));
            if (_groupExpansion.TryGetValue(group.Key, out var expanded)) viewModel.IsExpanded = expanded;
            if (SelectedEntry is not null && SelectedEntry.GroupKey == group.Key) viewModel.IsExpanded = true;
            Groups.Add(viewModel);
        }
        SubscribeGroupExpansion();
        OnPropertyChanged(nameof(HasMatches));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private void CaptureGroupExpansion()
    {
        if (_activeDocumentId == Guid.Empty) return;
        var collapsed = _collapsedGroupsByDocument.TryGetValue(_activeDocumentId, out var existing)
            ? existing
            : _collapsedGroupsByDocument[_activeDocumentId] = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var group in Groups)
        {
            _groupExpansion[group.Letter] = group.IsExpanded;
            if (group.IsExpanded) collapsed.Remove(group.Letter);
            else collapsed.Add(group.Letter);
        }
        _ = PersistExpansionAsync();
    }

    private void SubscribeGroupExpansion()
    {
        foreach (var group in Groups) group.ExpansionChanged += OnGroupExpansionChanged;
    }

    private void UnsubscribeGroupExpansion()
    {
        foreach (var group in Groups) group.ExpansionChanged -= OnGroupExpansionChanged;
    }

    private void OnGroupExpansionChanged(object? sender, bool isExpanded)
    {
        if (sender is not DictionaryLetterGroupViewModel group || _activeDocumentId == Guid.Empty) return;
        _groupExpansion[group.Letter] = isExpanded;
        var collapsed = _collapsedGroupsByDocument.TryGetValue(_activeDocumentId, out var existing)
            ? existing
            : _collapsedGroupsByDocument[_activeDocumentId] = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        if (isExpanded) collapsed.Remove(group.Letter);
        else collapsed.Add(group.Letter);
        _ = PersistExpansionAsync();
    }

    private async Task PersistExpansionAsync(CancellationToken cancellationToken = default)
    {
        if (_expansionStore is null) return;
        try
        {
            var snapshot = _collapsedGroupsByDocument.ToDictionary(
                item => item.Key,
                item => new HashSet<string>(item.Value, StringComparer.CurrentCultureIgnoreCase));
            await _expansionStore.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            _errors?.Report(exception, "save dictionary state", notifyUser: false);
        }
    }

    private void PublishEditorEntries(bool force = false)
    {
        if (!Editor.IsAttached) return;
        var entries = _entries
            .GroupBy(entry => DictionaryContentIndex.NormalizeKey(entry.Term), StringComparer.Ordinal)
            .Select(group => group.OrderBy(entry => entry.DocumentOrder).First())
            .ToArray();
        var signature = string.Join("\u001E", entries.Select(entry =>
            $"{entry.BlockId:D}\u001F{DictionaryContentIndex.NormalizeKey(entry.Term)}"));
        if (!force && signature == _lastEditorSignature) return;
        _lastEditorSignature = signature;
        Editor.Send(PluginId, "setEntries", new JsonObject
        {
            ["entries"] = new JsonArray(entries.Select(entry => (JsonNode)new JsonObject
            {
                ["blockId"] = entry.BlockId.ToString("D"),
                ["term"] = entry.Term
            }).ToArray())
        });
    }

    partial void OnSelectedEntryChanged(DictionaryEntryViewModel? value)
    {
        foreach (var entry in _entries) entry.IsSelected = ReferenceEquals(entry, value);
        if (value is not null)
        {
            var group = Groups.FirstOrDefault(candidate => candidate.Letter == value.GroupKey);
            if (group is not null) group.IsExpanded = true;
        }
        OnPropertyChanged(nameof(HasSelection));
        OpenSourceCommand.NotifyCanExecuteChanged();
    }

    partial void OnSearchTextChanged(string value) => RebuildGroups();

    private DocumentSession Session => _session ?? throw NotInitialized();
    private IMerdEditorPluginChannel Editor => _editor ?? throw NotInitialized();
    private IMerdWorkspaceNavigator Navigator => _navigator ?? throw NotInitialized();
    private IMerdToolPanelService ToolPanels => _toolPanels ?? throw NotInitialized();
    private IMessageService Messages => _messages ?? throw NotInitialized();
    private static InvalidOperationException NotInitialized()
        => new("Dictionary plug-in has not been initialized.");

    private sealed record EditorDefinitionSnapshot(Guid BlockId, string Term, string Content);
}
