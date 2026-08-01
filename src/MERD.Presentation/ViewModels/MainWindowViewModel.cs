using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Presentation.Abstractions;

namespace MERD.Presentation.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly DocumentSession _session;
    private readonly DocumentService _documents;
    private readonly DocumentStructureService _structure;
    private readonly AssetService _assets;
    private readonly ImportExportCoordinator _conversion;
    private readonly AutosaveCoordinator _autosave;
    private readonly IFileDialogService _files;
    private readonly IMessageService _messages;
    private readonly IErrorHandler _errors;
    private readonly IPageEditorGateway _editor;
    private readonly Dictionary<Guid, IReadOnlyList<EditorDefinitionSnapshot>> _liveDefinitionsByPageContentId = [];
    private DictionaryEntryViewModel[] _dictionaryEntries = [];
    private string? _lastEditorDictionarySignature;
    private readonly Dictionary<string, bool> _dictionaryGroupExpansion = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly Dictionary<Guid, bool> _navigationExpansion = [];
    private bool _navigating;
    private Guid? _displayedPageNodeId;

    public MainWindowViewModel(
        DocumentSession session,
        DocumentService documents,
        DocumentStructureService structure,
        AssetService assets,
        ImportExportCoordinator conversion,
        AutosaveCoordinator autosave,
        IFileDialogService files,
        IMessageService messages,
        IErrorHandler errors,
        IPageEditorGateway editor)
    {
        _session = session;
        _documents = documents;
        _structure = structure;
        _assets = assets;
        _conversion = conversion;
        _autosave = autosave;
        _files = files;
        _messages = messages;
        _errors = errors;
        _editor = editor;

        _session.StateChanged += (_, _) => UpdateWindowState();
        _editor.ContentChanged += (_, _) =>
        {
            _session.MarkDirty();
            UpdateWindowState();
        };
        _editor.StatusChanged += OnEditorStatusChanged;
        _editor.DefinitionsChanged += OnEditorDefinitionsChanged;
        _editor.DictionaryEntryActivated += OnDictionaryEntryActivated;

        NewCommand = Wrap(NewAsync, "create a new document");
        OpenCommand = Wrap(OpenAsync, "open a document");
        SaveCommand = Wrap(async () => { await SaveAsync(); }, "save the document");
        SaveAsCommand = Wrap(SaveAsAsync, "save the document under a new name");
        ImportCommand = Wrap(ImportAsync, "import a document");
        ExportPdfCommand = Wrap(ExportPdfAsync, "export PDF");
        ExportMarkdownCommand = Wrap(ExportMarkdownAsync, "export Markdown");

        AddChapterCommand = Wrap(AddChapterAsync, "create a chapter");
        AddPageCommand = Wrap(AddPageAsync, "create a page");
        RenameNodeCommand = Wrap(RenameSelectedAsync, "rename an item", () => SelectedNode is not null);
        DeleteNodeCommand = Wrap(DeleteSelectedAsync, "delete an item", () => SelectedNode is not null);

        InsertImageCommand = Wrap(InsertImageAsync, "insert an image", () => IsPageSelected);
        InsertMathCommand = Wrap(InsertMathAsync, "insert a formula", () => IsPageSelected);
        InsertDefinitionCommand = Wrap(InsertDefinitionAsync, "insert a dictionary entry", () => IsPageSelected);
        InsertDrawingCommand = new RelayCommand(() => _editor.InsertDrawing(new DrawingBlock()), () => IsPageSelected);
        SelectDictionaryEntryCommand = new RelayCommand<DictionaryEntryViewModel>(SelectDictionaryEntry);
        OpenDictionarySourceCommand = Wrap(
            OpenDictionarySourceAsync,
            "open a dictionary source",
            () => SelectedDictionaryEntry is not null);
        EditorCommand = new RelayCommand<string>(command =>
        {
            if (!string.IsNullOrWhiteSpace(command))
            {
                _editor.ExecuteCommand(command);
            }
        });

        RebuildTree();
        UpdateWindowState();
    }

    public event EventHandler<ToolPanelRequestedEventArgs>? ToolPanelRequested;

    public ObservableCollection<DocumentNodeViewModel> RootNodes { get; } = [];
    public ObservableCollection<DictionaryLetterGroupViewModel> DictionaryGroups { get; } = [];
    public IReadOnlyList<string> ParagraphRoles { get; } = ["Normal", "Title", "Heading 1", "Heading 2", "Heading 3", "Quote", "Code", "Caption"];
    public IReadOnlyList<string> FontFamilies { get; } = ["Arial", "Calibri", "Cambria", "Cascadia Mono", "Georgia", "Inter", "Segoe UI", "Times New Roman"];
    public IReadOnlyList<double> FontSizes { get; } = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 64, 72];
    public IReadOnlyList<double> ZoomLevels { get; } = [25, 50, 75, 100, 125, 150, 175, 200];

    public IAsyncRelayCommand NewCommand { get; }
    public IAsyncRelayCommand OpenCommand { get; }
    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand SaveAsCommand { get; }
    public IAsyncRelayCommand ImportCommand { get; }
    public IAsyncRelayCommand ExportPdfCommand { get; }
    public IAsyncRelayCommand ExportMarkdownCommand { get; }
    public IAsyncRelayCommand AddChapterCommand { get; }
    public IAsyncRelayCommand AddPageCommand { get; }
    public IAsyncRelayCommand RenameNodeCommand { get; }
    public IAsyncRelayCommand DeleteNodeCommand { get; }
    public IAsyncRelayCommand InsertImageCommand { get; }
    public IAsyncRelayCommand InsertMathCommand { get; }
    public IAsyncRelayCommand InsertDefinitionCommand { get; }
    public IRelayCommand InsertDrawingCommand { get; }
    public IRelayCommand<DictionaryEntryViewModel> SelectDictionaryEntryCommand { get; }
    public IAsyncRelayCommand OpenDictionarySourceCommand { get; }
    public IRelayCommand<string> EditorCommand { get; }

    [ObservableProperty] private DocumentNodeViewModel? _selectedNode;
    [ObservableProperty] private DictionaryEntryViewModel? _selectedDictionaryEntry;
    [ObservableProperty] private string _dictionarySearchText = string.Empty;
    [ObservableProperty] private string _windowTitle = "MERD";
    [ObservableProperty] private string _statusText = "Ready";
    [ObservableProperty] private int _wordCount;
    [ObservableProperty] private int _characterCount;
    [ObservableProperty] private double _zoomPercent = 100;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isBold;
    [ObservableProperty] private bool _isItalic;
    [ObservableProperty] private bool _isUnderline;
    [ObservableProperty] private bool _isStrike;
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _canRedo;
    [ObservableProperty] private string _selectedParagraphRole = "Normal";
    [ObservableProperty] private string _selectedFontFamily = "Segoe UI";
    [ObservableProperty] private double _selectedFontSize = 11;
    [ObservableProperty] private string? _selectedTextColor = "#202020";
    [ObservableProperty] private string? _selectedHighlightColor;

    public bool IsPageSelected => SelectedNode?.IsPage == true;
    public bool HasDictionaryEntries => _dictionaryEntries.Length != 0;
    public bool HasDictionaryMatches => DictionaryGroups.Count != 0;
    public string DictionaryListEmptyMessage => HasDictionaryEntries
        ? "No dictionary entries match the search."
        : "Add a Dictionary Entry from Insert or the toolbar.";
    public bool HasSelectedDictionaryEntry => SelectedDictionaryEntry is not null;
    public int DictionaryEntryCount => _dictionaryEntries.Length;
    public string DictionaryEntryCountLabel => DictionaryEntryCount == 1 ? "1 entry" : $"{DictionaryEntryCount} entries";

    public async Task InitializeAsync()
    {
        var candidate = await _autosave.FindLatestAsync();
        if (candidate is not null && await _messages.ConfirmAsync("MERD found a recoverable autosave. Recover it?"))
        {
            var result = await _documents.RecoverAsync(candidate.Path, candidate.OriginalPath);
            if (!result.Succeeded)
            {
                await _messages.ShowErrorAsync(result.Error ?? "Autosave recovery failed.");
            }
            else
            {
                StatusText = "Recovered autosave";
            }
        }

        ResetDictionaryCache();
        RebuildTree(_session.Project.Document.FindFirstPage()?.Id);
        await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
    }

    public async Task<bool> HasUnsavedChangesAsync()
    {
        await _editor.FlushAsync();
        return _session.IsDirty;
    }

    public Task<bool> SaveBeforeCloseAsync() => SaveAsync();

    public async Task NavigateAsync(DocumentNodeViewModel? target)
    {
        if (_navigating || (target == SelectedNode && target?.Id == _displayedPageNodeId))
        {
            return;
        }

        _navigating = true;
        try
        {
            await _editor.FlushAsync();
            SelectedNode = target;
            _session.CurrentPageNodeId = target?.IsPage == true ? target.Id : null;
            if (target?.Model.Page is { } page)
            {
                _editor.ShowPage(page, _session.Project);
                PublishEditorDictionary(force: true);
                _editor.Focus();
                _displayedPageNodeId = target.Id;
                StatusText = target.Title;
            }
            else
            {
                _editor.Clear();
                _displayedPageNodeId = null;
                WordCount = 0;
                CharacterCount = 0;
                CanUndo = false;
                CanRedo = false;
                IsBold = false;
                IsItalic = false;
                IsUnderline = false;
                IsStrike = false;
                StatusText = target is null ? "No page selected" : $"{target.Title} — chapter";
            }
            NotifyCommandStates();
        }
        finally
        {
            _navigating = false;
        }
    }

    public bool CanMoveNode(
        DocumentNodeViewModel source,
        DocumentNodeViewModel? target,
        DocumentNodeMovePlacement placement)
        => _structure.CanMove(source.Model, target?.Model, placement);

    public async Task MoveNodeAsync(
        DocumentNodeViewModel source,
        DocumentNodeViewModel? target,
        DocumentNodeMovePlacement placement)
    {
        await _editor.FlushAsync();
        var selectedId = SelectedNode?.Id;
        if (!_structure.Move(source.Model, target?.Model, placement))
        {
            return;
        }

        RebuildTree(selectedId);
        await NavigateAsync(FindViewModel(selectedId));
        StatusText = $"Moved {source.Title}";
    }

    public async Task HandleDroppedFileAsync(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".merd")
        {
            if (await ConfirmDiscardAsync()) await OpenPathAsync(path);
        }
        else if (extension is ".md" or ".markdown" or ".docx")
        {
            if (await ConfirmDiscardAsync()) await ImportPathAsync(path);
        }
        else if (extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp")
        {
            if (!IsPageSelected) await _messages.ShowInfoAsync("Select a page before inserting an image.");
            else await AddImageFromPathAsync(path);
        }
        else
        {
            await _messages.ShowInfoAsync($"Unsupported format: {extension}");
        }
    }

    public async Task AutosaveAsync()
    {
        try
        {
            await _editor.FlushAsync();
            if (await _autosave.SaveIfNeededAsync())
            {
                StatusText = "Autosaved";
            }
        }
        catch (Exception ex)
        {
            _errors.Report(ex, "autosave", false);
            StatusText = "Autosave failed; see logs";
        }
    }

    public void SetZoom(double percent)
    {
        ZoomPercent = ZoomLevels.OrderBy(level => Math.Abs(level - percent)).First();
        _editor.SetZoom(ZoomPercent / 100d);
    }

    public void SetFontFamily(string value) { SelectedFontFamily = value; _editor.ExecuteCommand("setFontFamily", value); }
    public void SetFontSize(double value) { SelectedFontSize = value; _editor.ExecuteCommand("setFontSize", value); }
    public void SetParagraphRole(string value) { SelectedParagraphRole = value; _editor.ExecuteCommand("setParagraphRole", value); }
    public void SetTextColor(string value) { SelectedTextColor = value; _editor.ExecuteCommand("setColor", value); }

    public void SetHighlight(string? value)
    {
        SelectedHighlightColor = value;
        _editor.ExecuteCommand(value is null ? "unsetHighlight" : "setHighlight", value);
    }

    private AsyncRelayCommand Wrap(Func<Task> action, string operation, Func<bool>? canExecute = null)
    {
        Func<Task> execute = () => _errors.RunAsync(operation, action);
        return canExecute is null
            ? new AsyncRelayCommand(execute)
            : new AsyncRelayCommand(execute, canExecute);
    }

    private async Task NewAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        _documents.New();
        ResetDictionaryCache();
        RebuildTree();
        await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
        StatusText = "New document";
    }

    private async Task OpenAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var path = await _files.OpenProjectAsync();
        if (path is not null) await OpenPathAsync(path);
    }

    private async Task OpenPathAsync(string path)
    {
        IsBusy = true;
        try
        {
            var result = await _documents.OpenAsync(path);
            if (!result.Succeeded)
            {
                await _messages.ShowErrorAsync(result.Error ?? "Open failed.");
                return;
            }

            ResetDictionaryCache();
            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
            StatusText = "Document opened";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> SaveAsync()
    {
        await _editor.FlushAsync();
        var path = _session.CurrentPath ?? await _files.SaveProjectAsync(SafeFileName(_session.Project.Document.Title) + ".merd");
        if (path is null) return false;
        IsBusy = true;
        try
        {
            var result = await _documents.SaveAsync(path);
            if (!result.Succeeded)
            {
                await _messages.ShowErrorAsync(result.Error ?? "Save failed.");
                return false;
            }
            await _autosave.DeleteCurrentAsync();
            StatusText = "Document saved";
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveAsAsync()
    {
        var path = await _files.SaveProjectAsync(SafeFileName(_session.Project.Document.Title) + ".merd");
        if (path is null) return;
        await _editor.FlushAsync();
        var result = await _documents.SaveAsync(path);
        if (!result.Succeeded) await _messages.ShowErrorAsync(result.Error ?? "Save failed.");
        else StatusText = "Document saved";
    }

    private async Task ImportAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var path = await _files.OpenImportFileAsync();
        if (path is not null) await ImportPathAsync(path);
    }

    private async Task ImportPathAsync(string path)
    {
        IsBusy = true;
        try
        {
            var result = await _conversion.ImportAsync(path);
            if (!result.Succeeded)
            {
                await _messages.ShowErrorAsync(result.Error ?? "Import failed.");
                return;
            }

            ResetDictionaryCache();
            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
            StatusText = "Imported; save as .merd";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExportPdfAsync()
    {
        await _editor.FlushAsync();
        var path = await _files.SavePdfAsync(SafeFileName(_session.Project.Document.Title) + ".pdf");
        if (path is null) return;
        var result = await _conversion.ExportAsync(path);
        if (!result.Succeeded) await _messages.ShowErrorAsync(result.Error ?? "PDF export failed.");
        else StatusText = "PDF exported";
    }

    private async Task ExportMarkdownAsync()
    {
        await _editor.FlushAsync();
        var path = await _files.SaveMarkdownAsync(SafeFileName(_session.Project.Document.Title) + ".md");
        if (path is null) return;
        var result = await _conversion.ExportAsync(path);
        if (!result.Succeeded) await _messages.ShowErrorAsync(result.Error ?? "Markdown export failed.");
        else StatusText = "Markdown exported";
    }

    private async Task AddChapterAsync()
    {
        var title = await _messages.PromptAsync("Chapter name:", "New chapter");
        if (title is null) return;
        var node = _structure.AddChapter(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await NavigateAsync(FindViewModel(node.Id));
    }

    private async Task AddPageAsync()
    {
        var title = await _messages.PromptAsync("Page name:", "New page");
        if (title is null) return;
        var node = _structure.AddPage(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        await NavigateAsync(FindViewModel(node.Id));
    }

    private async Task RenameSelectedAsync()
    {
        var node = SelectedNode;
        if (node is null) return;

        var title = await _messages.PromptAsync("New name:", node.Title);
        if (title is null || !_structure.Rename(node.Model, title))
        {
            return;
        }

        node.RefreshTitleFromModel();
        if (ReferenceEquals(SelectedNode, node))
        {
            StatusText = node.IsPage ? node.Title : $"{node.Title} — chapter";
        }

        RefreshDictionary();
        UpdateWindowState();
    }

    private async Task DeleteSelectedAsync()
    {
        if (SelectedNode is null) return;
        if (!await _messages.ConfirmAsync($"Delete '{SelectedNode.Title}' and all of its contents?")) return;
        if (!_structure.Delete(SelectedNode.Model))
        {
            await _messages.ShowInfoAsync("The last page cannot be deleted.");
            return;
        }
        RebuildTree();
        await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
    }

    private async Task InsertImageAsync()
    {
        var path = await _files.OpenImageAsync();
        if (path is not null) await AddImageFromPathAsync(path);
    }

    private async Task AddImageFromPathAsync(string path)
    {
        try
        {
            var asset = await _assets.AddFileAsync(path);
            _editor.InsertImage(new ImageBlock { AssetId = asset.Id, AltText = Path.GetFileNameWithoutExtension(asset.FileName) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            await _messages.ShowErrorAsync(ex.Message);
        }
    }

    private async Task InsertMathAsync()
    {
        var latex = await _messages.PromptMultilineAsync("LaTeX formula:", @"f(x) = \frac{x^2 + 1}{x - 3}");
        if (!string.IsNullOrWhiteSpace(latex)) _editor.InsertMath(new MathBlock { Latex = latex.Trim() });
    }

    private async Task InsertDefinitionAsync()
    {
        var rawTerm = await _messages.PromptAsync("Dictionary term:", string.Empty, "New dictionary entry");
        if (rawTerm is null) return;

        var term = DocumentDictionaryIndex.NormalizeDisplayTerm(rawTerm);
        if (term.Length == 0)
        {
            await _messages.ShowInfoAsync("Enter a word or phrase for the dictionary entry.");
            return;
        }
        if (term.Length > DocumentDictionaryIndex.MaxTermLength)
        {
            await _messages.ShowInfoAsync($"Dictionary terms can contain at most {DocumentDictionaryIndex.MaxTermLength} characters.");
            return;
        }

        var key = DocumentDictionaryIndex.NormalizeKey(term);
        var existing = _dictionaryEntries.FirstOrDefault(entry => DocumentDictionaryIndex.NormalizeKey(entry.Term) == key);
        if (existing is not null)
        {
            SelectDictionaryEntry(existing);
            await _messages.ShowInfoAsync($"“{existing.Term}” already exists in this document's dictionary.");
            return;
        }

        var definition = new DefinitionBlock
        {
            Term = term,
            Blocks = [ParagraphBlock.FromText(string.Empty)]
        };
        _editor.InsertDefinition(definition);

        if (SelectedNode?.Model.Page is { } currentPage)
        {
            var definitions = _liveDefinitionsByPageContentId.TryGetValue(currentPage.Id, out var live)
                ? live.ToList()
                : DocumentDictionaryIndex.EnumerateDefinitions(currentPage.Blocks)
                    .Select(item => new EditorDefinitionSnapshot(item.Id, item.Term, item.PlainText))
                    .ToList();
            definitions.Add(new EditorDefinitionSnapshot(definition.Id, definition.Term, string.Empty));
            _liveDefinitionsByPageContentId[currentPage.Id] = definitions;
            RefreshDictionary();
            SelectedDictionaryEntry = _dictionaryEntries.FirstOrDefault(entry => entry.BlockId == definition.Id);
        }

        ToolPanelRequested?.Invoke(this, new ToolPanelRequestedEventArgs("dictionary"));
    }

    private async Task OpenDictionarySourceAsync()
    {
        var entry = SelectedDictionaryEntry;
        if (entry is null) return;

        var page = FindViewModel(entry.PageNodeId);
        if (page is null)
        {
            await _messages.ShowInfoAsync("The page containing this definition no longer exists.");
            return;
        }

        await NavigateAsync(page);
        _editor.FocusDefinition(entry.BlockId);
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        await _editor.FlushAsync();
        if (!_session.IsDirty) return true;
        if (await _messages.ConfirmAsync("Save the current changes before continuing?")) return await SaveAsync();
        return await _messages.ConfirmAsync("Continue without saving? Changes will be lost.");
    }

    private void RebuildTree(Guid? selectId = null)
    {
        var desiredId = selectId ?? SelectedNode?.Id ?? _session.CurrentPageNodeId;
        CaptureNavigationExpansion();
        PruneNavigationExpansion();

        RootNodes.Clear();
        for (var index = 0; index < _session.Project.Document.Nodes.Count; index++)
        {
            var node = _session.Project.Document.Nodes[index];
            RootNodes.Add(new DocumentNodeViewModel(
                node,
                isLastSibling: index == _session.Project.Document.Nodes.Count - 1,
                expansionStates: _navigationExpansion));
        }
        SelectedNode = FindViewModel(desiredId);
        NotifyCommandStates();
        RefreshDictionary();
        UpdateWindowState();
    }

    private void CaptureNavigationExpansion()
    {
        foreach (var node in RootNodes.SelectMany(root => root.Traverse()).Where(node => node.IsContainer))
        {
            _navigationExpansion[node.Id] = node.IsExpanded;
        }
    }

    private void PruneNavigationExpansion()
    {
        var currentContainerIds = _session.Project.Document.Traverse()
            .Where(node => node.IsContainer)
            .Select(node => node.Id)
            .ToHashSet();

        foreach (var staleId in _navigationExpansion.Keys.Where(id => !currentContainerIds.Contains(id)).ToArray())
        {
            _navigationExpansion.Remove(staleId);
        }
    }

    private DocumentNodeViewModel? FindViewModel(Guid? id)
        => id is null ? null : RootNodes.SelectMany(root => root.Traverse()).FirstOrDefault(node => node.Id == id.Value);

    private void OnEditorStatusChanged(object? sender, EditorStatusChangedEventArgs e)
    {
        WordCount = e.WordCount;
        CharacterCount = e.CharacterCount;
        ZoomPercent = Math.Round(e.ZoomFactor * 100);
        CanUndo = e.CanUndo;
        CanRedo = e.CanRedo;
        IsBold = e.Bold;
        IsItalic = e.Italic;
        IsUnderline = e.Underline;
        IsStrike = e.Strike;
        SelectedParagraphRole = DisplayRole(e.ParagraphRole);
        if (!string.IsNullOrWhiteSpace(e.FontFamily)) SelectedFontFamily = e.FontFamily;
        if (e.FontSize is > 0) SelectedFontSize = e.FontSize.Value;
        if (!string.IsNullOrWhiteSpace(e.Foreground)) SelectedTextColor = e.Foreground;
        SelectedHighlightColor = string.IsNullOrWhiteSpace(e.Highlight) ? null : e.Highlight;
    }

    private void OnEditorDefinitionsChanged(object? sender, EditorDefinitionsChangedEventArgs e)
    {
        if (_liveDefinitionsByPageContentId.TryGetValue(e.PageId, out var current) &&
            current.SequenceEqual(e.Definitions))
        {
            return;
        }

        _liveDefinitionsByPageContentId[e.PageId] = e.Definitions;
        RefreshDictionary();
    }

    private void OnDictionaryEntryActivated(object? sender, EditorDictionaryEntryActivatedEventArgs e)
    {
        var entry = _dictionaryEntries.FirstOrDefault(candidate => candidate.BlockId == e.BlockId);
        if (entry is null) return;
        SelectDictionaryEntry(entry);
    }

    private void SelectDictionaryEntry(DictionaryEntryViewModel? entry)
    {
        if (entry is null) return;
        SelectedDictionaryEntry = entry;
        ToolPanelRequested?.Invoke(this, new ToolPanelRequestedEventArgs("dictionary"));
    }

    private void ResetDictionaryCache()
    {
        _liveDefinitionsByPageContentId.Clear();
        _lastEditorDictionarySignature = null;
        SelectedDictionaryEntry = null;
        RefreshDictionary();
    }

    private void RefreshDictionary()
    {
        var selectedBlockId = SelectedDictionaryEntry?.BlockId;
        _dictionaryEntries = BuildDictionaryEntries();
        SelectedDictionaryEntry = selectedBlockId is null
            ? null
            : _dictionaryEntries.FirstOrDefault(entry => entry.BlockId == selectedBlockId.Value);

        RebuildDictionaryGroups();
        OnPropertyChanged(nameof(HasDictionaryEntries));
        OnPropertyChanged(nameof(DictionaryEntryCount));
        OnPropertyChanged(nameof(DictionaryEntryCountLabel));
        OnPropertyChanged(nameof(HasSelectedDictionaryEntry));
        OpenDictionarySourceCommand.NotifyCanExecuteChanged();
        PublishEditorDictionary();
    }

    private void RebuildDictionaryGroups()
    {
        foreach (var existingGroup in DictionaryGroups)
        {
            _dictionaryGroupExpansion[existingGroup.Letter] = existingGroup.IsExpanded;
        }

        var search = DictionarySearchText?.Trim() ?? string.Empty;
        var visibleEntries = string.IsNullOrEmpty(search)
            ? _dictionaryEntries
            : _dictionaryEntries.Where(entry =>
                entry.Term.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                entry.DefinitionText.Contains(search, StringComparison.CurrentCultureIgnoreCase))
                .ToArray();

        DictionaryGroups.Clear();
        foreach (var group in visibleEntries
                     .GroupBy(entry => entry.GroupKey)
                     .OrderBy(group => group.Key == "#" ? 1 : 0)
                     .ThenBy(group => group.Key, StringComparer.CurrentCulture))
        {
            var letterGroup = new DictionaryLetterGroupViewModel(
                group.Key,
                group.OrderBy(entry => entry.Term, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(entry => entry.DocumentOrder));
            if (_dictionaryGroupExpansion.TryGetValue(group.Key, out var isExpanded))
            {
                letterGroup.IsExpanded = isExpanded;
            }
            if (SelectedDictionaryEntry is not null &&
                string.Equals(SelectedDictionaryEntry.GroupKey, group.Key, StringComparison.CurrentCulture))
            {
                letterGroup.IsExpanded = true;
                _dictionaryGroupExpansion[group.Key] = true;
            }

            DictionaryGroups.Add(letterGroup);
        }

        OnPropertyChanged(nameof(HasDictionaryMatches));
        OnPropertyChanged(nameof(DictionaryListEmptyMessage));
    }

    private DictionaryEntryViewModel[] BuildDictionaryEntries()
    {
        var result = new List<DictionaryEntryViewModel>();
        var order = 0;
        var pageNodes = _session.Project.Document.Traverse()
            .Where(node => node.IsPage && node.Page is not null)
            .ToArray();
        var validPageContentIds = pageNodes.Select(node => node.Page!.Id).ToHashSet();

        foreach (var stalePageId in _liveDefinitionsByPageContentId.Keys.Where(id => !validPageContentIds.Contains(id)).ToArray())
        {
            _liveDefinitionsByPageContentId.Remove(stalePageId);
        }

        foreach (var pageNode in pageNodes)
        {
            var definitions = _liveDefinitionsByPageContentId.TryGetValue(pageNode.Page!.Id, out var live)
                ? live
                : DocumentDictionaryIndex.EnumerateDefinitions(pageNode.Page.Blocks)
                    .Select(definition => new EditorDefinitionSnapshot(
                        definition.Id,
                        definition.Term,
                        definition.PlainText))
                    .ToArray();

            foreach (var definition in definitions)
            {
                var term = DocumentDictionaryIndex.NormalizeDisplayTerm(definition.Term);
                if (term.Length == 0) continue;

                result.Add(new DictionaryEntryViewModel(new DictionaryEntryReference(
                    definition.BlockId,
                    term,
                    definition.Content?.Trim() ?? string.Empty,
                    pageNode.Id,
                    pageNode.Title,
                    order++)));
            }
        }

        return result
            .OrderBy(entry => entry.Term, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.DocumentOrder)
            .ToArray();
    }

    private EditorDictionaryEntry[] CreateEditorDictionary()
        => _dictionaryEntries
            .GroupBy(entry => DocumentDictionaryIndex.NormalizeKey(entry.Term), StringComparer.Ordinal)
            .Select(group => group.OrderBy(entry => entry.DocumentOrder).First())
            .Select(entry => new EditorDictionaryEntry(entry.BlockId, entry.Term))
            .ToArray();

    private void PublishEditorDictionary(bool force = false)
    {
        if (!_editor.IsAttached)
        {
            return;
        }

        var entries = CreateEditorDictionary();
        var signature = string.Join(
            "\u001E",
            entries.Select(entry => $"{entry.BlockId:D}\u001F{DocumentDictionaryIndex.NormalizeKey(entry.Term)}"));
        if (!force && string.Equals(signature, _lastEditorDictionarySignature, StringComparison.Ordinal))
        {
            return;
        }

        _lastEditorDictionarySignature = signature;
        _editor.SetDictionaryEntries(entries);
    }

    private void UpdateWindowState()
        => WindowTitle = $"{(_session.IsDirty ? "*" : string.Empty)}{_session.Project.Document.Title} — MERD";

    partial void OnSelectedNodeChanged(DocumentNodeViewModel? value)
    {
        OnPropertyChanged(nameof(IsPageSelected));
        NotifyCommandStates();
    }

    partial void OnSelectedDictionaryEntryChanged(DictionaryEntryViewModel? value)
    {
        foreach (var entry in _dictionaryEntries)
        {
            entry.IsSelected = ReferenceEquals(entry, value);
        }

        if (value is not null)
        {
            var selectedGroup = DictionaryGroups.FirstOrDefault(group =>
                string.Equals(group.Letter, value.GroupKey, StringComparison.CurrentCulture));
            if (selectedGroup is not null)
            {
                selectedGroup.IsExpanded = true;
                _dictionaryGroupExpansion[selectedGroup.Letter] = true;
            }
        }

        OnPropertyChanged(nameof(HasSelectedDictionaryEntry));
        OpenDictionarySourceCommand.NotifyCanExecuteChanged();
    }

    partial void OnDictionarySearchTextChanged(string value) => RebuildDictionaryGroups();

    private void NotifyCommandStates()
    {
        RenameNodeCommand.NotifyCanExecuteChanged();
        DeleteNodeCommand.NotifyCanExecuteChanged();
        InsertImageCommand.NotifyCanExecuteChanged();
        InsertMathCommand.NotifyCanExecuteChanged();
        InsertDefinitionCommand.NotifyCanExecuteChanged();
        InsertDrawingCommand.NotifyCanExecuteChanged();
    }

    private static string DisplayRole(string value) => value switch
    {
        "title" => "Title", "heading1" => "Heading 1", "heading2" => "Heading 2", "heading3" => "Heading 3",
        "quote" => "Quote", "code" => "Code", "caption" => "Caption", _ => "Normal"
    };

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "document" : safe;
    }
}

public sealed class ToolPanelRequestedEventArgs(string panelId) : EventArgs
{
    public string PanelId { get; } = panelId;
}
