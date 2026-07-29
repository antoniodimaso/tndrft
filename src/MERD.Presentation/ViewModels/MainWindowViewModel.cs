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
    private readonly DocumentService _documentService;
    private readonly DocumentStructureService _structureService;
    private readonly AssetService _assetService;
    private readonly ImportExportCoordinator _importExport;
    private readonly AutosaveCoordinator _autosave;
    private readonly IFileDialogService _dialogs;
    private readonly IMessageService _messages;
    private readonly IErrorHandler _errors;
    private readonly IPageEditorGateway _editor;
    private bool _navigating;
    private Guid? _displayedPageId;

    public MainWindowViewModel(
        DocumentSession session,
        DocumentService documentService,
        DocumentStructureService structureService,
        AssetService assetService,
        ImportExportCoordinator importExport,
        AutosaveCoordinator autosave,
        IFileDialogService dialogs,
        IMessageService messages,
        IErrorHandler errors,
        IPageEditorGateway editor)
    {
        _session = session;
        _documentService = documentService;
        _structureService = structureService;
        _assetService = assetService;
        _importExport = importExport;
        _autosave = autosave;
        _dialogs = dialogs;
        _messages = messages;
        _errors = errors;
        _editor = editor;

        _session.StateChanged += OnSessionStateChanged;
        _editor.ContentChanged += OnEditorContentChanged;
        _editor.StatusChanged += OnEditorStatusChanged;

        NewCommand = new AsyncRelayCommand(() => _errors.RunAsync("create a new document", NewAsync));
        OpenCommand = new AsyncRelayCommand(() => _errors.RunAsync("open a document", OpenAsync));
        SaveCommand = new AsyncRelayCommand(() => _errors.RunAsync("save the document", async () => { await SaveAsync().ConfigureAwait(true); }));
        SaveAsCommand = new AsyncRelayCommand(() => _errors.RunAsync("save the document under a new name", SaveAsAsync));
        ImportCommand = new AsyncRelayCommand(() => _errors.RunAsync("import a document", ImportAsync));
        ExportPdfCommand = new AsyncRelayCommand(() => _errors.RunAsync("export the document as PDF", ExportPdfAsync));
        ExportMarkdownCommand = new AsyncRelayCommand(() => _errors.RunAsync("export the document as Markdown", ExportMarkdownAsync));
        AddChapterCommand = new RelayCommand(() => _errors.Run("create a chapter", AddChapter));
        AddSubchapterCommand = new RelayCommand(() => _errors.Run("create a subchapter", AddSubchapter));
        AddPageCommand = new RelayCommand(() => _errors.Run("create a page", AddPage));
        RenameNodeCommand = new RelayCommand(() => _errors.Run("rename a document item", RenameSelectedNode), () => SelectedNode is not null);
        DeleteNodeCommand = new RelayCommand(() => _errors.Run("delete a document item", DeleteSelectedNode), () => SelectedNode is not null);
        InsertImageCommand = new AsyncRelayCommand(() => _errors.RunAsync("insert an image", InsertImageAsync), () => SelectedNode?.IsPage == true);
        InsertMathCommand = new RelayCommand(() => _errors.Run("insert a formula", InsertMath), () => SelectedNode?.IsPage == true);
        InsertDrawingCommand = new RelayCommand(() => _errors.Run("insert a drawing box", InsertDrawing), () => SelectedNode?.IsPage == true);

        RebuildTree();
        UpdateWindowState();
    }

    public ObservableCollection<DocumentNodeViewModel> RootNodes { get; } = [];

    public bool IsPageSelected => SelectedNode?.IsPage == true;

    public IAsyncRelayCommand NewCommand { get; }
    public IAsyncRelayCommand OpenCommand { get; }
    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand SaveAsCommand { get; }
    public IAsyncRelayCommand ImportCommand { get; }
    public IAsyncRelayCommand ExportPdfCommand { get; }
    public IAsyncRelayCommand ExportMarkdownCommand { get; }
    public IRelayCommand AddChapterCommand { get; }
    public IRelayCommand AddSubchapterCommand { get; }
    public IRelayCommand AddPageCommand { get; }
    public IRelayCommand RenameNodeCommand { get; }
    public IRelayCommand DeleteNodeCommand { get; }
    public IAsyncRelayCommand InsertImageCommand { get; }
    public IRelayCommand InsertMathCommand { get; }
    public IRelayCommand InsertDrawingCommand { get; }

    [ObservableProperty]
    private DocumentNodeViewModel? _selectedNode;

    [ObservableProperty]
    private string _windowTitle = "MERD";

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private int _wordCount;

    [ObservableProperty]
    private int _characterCount;

    [ObservableProperty]
    private double _zoomPercent = 100d;

    [ObservableProperty]
    private bool _isNavigationVisible = true;

    [ObservableProperty]
    private bool _isBusy;

    public async Task InitializeAsync()
    {
        var candidate = await _autosave.FindLatestAsync().ConfigureAwait(true);
        if (candidate is not null && _messages.Confirm(
                "MERD found an autosave from a previous session. Recover it?"))
        {
            var recovery = await _documentService.RecoverAsync(candidate.Path, candidate.OriginalPath).ConfigureAwait(true);
            if (recovery.Succeeded)
            {
                RebuildTree(_session.Project.Document.FindFirstPage()?.Id);
                StatusText = "Document recovered from autosave";
            }
            else
            {
                _messages.ShowError(recovery.Error ?? "Autosave recovery failed.");
            }
        }

        var first = FindViewModel(_session.Project.Document.FindFirstPage()?.Id);
        if (first is not null)
        {
            await NavigateAsync(first).ConfigureAwait(true);
        }
    }

    public async Task<bool> RequestCloseAsync()
    {
        _editor.Flush();
        if (!_session.IsDirty)
        {
            return true;
        }

        var save = _messages.Confirm("The document contains unsaved changes. Save them before exiting?", "MERD");
        if (!save)
        {
            return _messages.Confirm("Close anyway and discard the changes?", "MERD");
        }

        return await SaveAsync().ConfigureAwait(true);
    }

    public async Task NavigateAsync(DocumentNodeViewModel? target)
    {
        if (_navigating || (target == SelectedNode && target?.Id == _displayedPageId))
        {
            return;
        }

        _navigating = true;
        try
        {
            _editor.Flush();
            SelectedNode = target;
            _session.CurrentPageNodeId = target?.IsPage == true ? target.Id : null;

            if (target?.Model.Page is { } page)
            {
                _editor.ShowPage(page, _session.Project);
                _editor.Focus();
                _displayedPageId = target.Id;
                StatusText = target.Title;
            }
            else
            {
                _editor.Clear();
                _displayedPageId = null;
                StatusText = target is null ? "No page selected" : "Select a page";
            }

            NotifyCommandStates();
        }
        finally
        {
            _navigating = false;
        }

        await Task.CompletedTask;
    }


    public async Task HandleDroppedFileAsync(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".merd")
        {
            if (await ConfirmDiscardIfNeededAsync().ConfigureAwait(true))
            {
                await OpenPathAsync(path).ConfigureAwait(true);
            }
            return;
        }

        if (extension is ".md" or ".markdown" or ".docx")
        {
            if (await ConfirmDiscardIfNeededAsync().ConfigureAwait(true))
            {
                await ImportPathAsync(path).ConfigureAwait(true);
            }
            return;
        }

        if (extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp")
        {
            if (SelectedNode?.IsPage != true)
            {
                _messages.ShowInfo("Select a page before inserting an image.");
                return;
            }

            try
            {
                var asset = await _assetService.AddFileAsync(path).ConfigureAwait(true);
                _editor.InsertImage(new ImageBlock
                {
                    AssetId = asset.Id,
                    AltText = Path.GetFileNameWithoutExtension(asset.FileName)
                });
                StatusText = "Image inserted";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _messages.ShowError(exception.Message);
            }
            return;
        }

        _messages.ShowInfo($"Unsupported format: {extension}");
    }

    public async Task AutosaveAsync()
    {
        try
        {
            _editor.Flush();
            if (await _autosave.SaveIfNeededAsync().ConfigureAwait(true))
            {
                StatusText = "Autosave completed";
            }
        }
        catch (Exception exception)
        {
            _errors.Report(exception, "autosave the document", notifyUser: false);
            StatusText = "Autosave failed; details were written to the log";
        }
    }

    public void SetZoom(double percent)
    {
        ZoomPercent = Math.Clamp(percent, 50d, 200d);
        _editor.SetZoom(ZoomPercent / 100d);
    }

    public void ToggleNavigation() => IsNavigationVisible = !IsNavigationVisible;

    private async Task NewAsync()
    {
        if (!await ConfirmDiscardIfNeededAsync().ConfigureAwait(true))
        {
            return;
        }

        _documentService.New();
        RebuildTree();
        await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id)).ConfigureAwait(true);
        StatusText = "New document";
    }

    private async Task OpenAsync()
    {
        if (!await ConfirmDiscardIfNeededAsync().ConfigureAwait(true))
        {
            return;
        }

        var path = _dialogs.OpenProject();
        if (path is not null)
        {
            await OpenPathAsync(path).ConfigureAwait(true);
        }
    }

    private async Task OpenPathAsync(string path)
    {
        IsBusy = true;
        try
        {
            var result = await _documentService.OpenAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                _messages.ShowError(result.Error ?? "Could not open the document.");
                return;
            }

            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id)).ConfigureAwait(true);
            StatusText = "Document opened";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> SaveAsync()
    {
        _editor.Flush();
        var path = _session.CurrentPath;
        if (path is null)
        {
            path = _dialogs.SaveProject(SafeFileName(_session.Project.Document.Title) + ".merd");
            if (path is null)
            {
                return false;
            }
        }

        IsBusy = true;
        try
        {
            var result = await _documentService.SaveAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                _messages.ShowError(result.Error ?? "Save failed.");
                return false;
            }

            await _autosave.DeleteCurrentAsync().ConfigureAwait(true);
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
        _editor.Flush();
        var path = _dialogs.SaveProject(SafeFileName(_session.Project.Document.Title) + ".merd");
        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _documentService.SaveAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                _messages.ShowError(result.Error ?? "Save failed.");
                return;
            }

            await _autosave.DeleteCurrentAsync().ConfigureAwait(true);
            StatusText = "Document saved as";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ImportAsync()
    {
        if (!await ConfirmDiscardIfNeededAsync().ConfigureAwait(true))
        {
            return;
        }

        var path = _dialogs.OpenImportFile();
        if (path is not null)
        {
            await ImportPathAsync(path).ConfigureAwait(true);
        }
    }

    private async Task ImportPathAsync(string path)
    {
        IsBusy = true;
        try
        {
            var result = await _importExport.ImportAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                _messages.ShowError(result.Error ?? "Import failed.");
                return;
            }

            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id)).ConfigureAwait(true);
            StatusText = "Document imported; save it as a .merd file";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExportPdfAsync()
    {
        _editor.Flush();
        var path = _dialogs.SavePdf(SafeFileName(_session.Project.Document.Title) + ".pdf");
        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _importExport.ExportAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                _messages.ShowError(result.Error ?? "PDF export failed.");
                return;
            }

            StatusText = "PDF exported";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExportMarkdownAsync()
    {
        _editor.Flush();
        var path = _dialogs.SaveMarkdown(SafeFileName(_session.Project.Document.Title) + ".md");
        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _importExport.ExportAsync(path).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                _messages.ShowError(result.Error ?? "Markdown export failed.");
                return;
            }

            StatusText = "Markdown exported";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void AddChapter()
    {
        var title = _messages.Prompt("Chapter name:", "New chapter");
        if (title is null)
        {
            return;
        }

        var node = _structureService.AddChapter(title);
        RebuildTree(node.Id);
        _ = _errors.RunAsync("navigate to the new chapter", () => NavigateAsync(FindViewModel(node.Id)));
    }

    private void AddSubchapter()
    {
        var title = _messages.Prompt("Subchapter name:", "New subchapter");
        if (title is null)
        {
            return;
        }

        var node = _structureService.AddSubchapter(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        _ = _errors.RunAsync("navigate to the new subchapter", () => NavigateAsync(FindViewModel(node.Id)));
    }

    private void AddPage()
    {
        var title = _messages.Prompt("Page name:", "New page");
        if (title is null)
        {
            return;
        }

        var node = _structureService.AddPage(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        _ = _errors.RunAsync("navigate to the new page", () => NavigateAsync(FindViewModel(node.Id)));
    }

    private void RenameSelectedNode()
    {
        if (SelectedNode is null)
        {
            return;
        }

        var title = _messages.Prompt("New name:", SelectedNode.Title);
        if (title is not null && _structureService.Rename(SelectedNode.Model, title))
        {
            SelectedNode.Title = SelectedNode.Model.Title;
            UpdateWindowState();
        }
    }

    private void DeleteSelectedNode()
    {
        if (SelectedNode is null)
        {
            return;
        }

        if (!_messages.Confirm($"Delete '{SelectedNode.Title}' and all of its contents?"))
        {
            return;
        }

        if (!_structureService.Delete(SelectedNode.Model))
        {
            _messages.ShowInfo("The document's last page cannot be deleted.");
            return;
        }

        RebuildTree();
        _ = _errors.RunAsync("navigate after deleting an item", () => NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id)));
    }

    private async Task InsertImageAsync()
    {
        var path = _dialogs.OpenImage();
        if (path is null)
        {
            return;
        }

        try
        {
            var asset = await _assetService.AddFileAsync(path).ConfigureAwait(true);
            _editor.InsertImage(new ImageBlock
            {
                AssetId = asset.Id,
                AltText = Path.GetFileNameWithoutExtension(asset.FileName)
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError(exception.Message);
        }
    }

    private void InsertMath()
    {
        var latex = _messages.PromptMultiline("LaTeX formula:", @"f(x) = \frac{x^2 + 1}{x - 3}");
        if (latex is not null)
        {
            _editor.InsertMath(new MathBlock { Latex = latex.Trim() });
        }
    }

    private void InsertDrawing() => _editor.InsertDrawing(new DrawingBlock());

    private async Task<bool> ConfirmDiscardIfNeededAsync()
    {
        _editor.Flush();
        if (!_session.IsDirty)
        {
            return true;
        }

        if (_messages.Confirm("Save the current changes before continuing?"))
        {
            return await SaveAsync().ConfigureAwait(true);
        }

        return _messages.Confirm("Continue without saving? The changes will be lost.");
    }

    private void RebuildTree(Guid? selectId = null)
    {
        var desiredId = selectId ?? SelectedNode?.Id ?? _session.CurrentPageNodeId;
        RootNodes.Clear();
        foreach (var node in _session.Project.Document.Nodes)
        {
            RootNodes.Add(new DocumentNodeViewModel(node));
        }

        SelectedNode = FindViewModel(desiredId);
        NotifyCommandStates();
        UpdateWindowState();
    }

    private DocumentNodeViewModel? FindViewModel(Guid? id)
    {
        if (id is null)
        {
            return null;
        }

        return RootNodes.SelectMany(root => root.Traverse()).FirstOrDefault(node => node.Id == id.Value);
    }

    private void OnSessionStateChanged(object? sender, EventArgs eventArgs) => UpdateWindowState();

    private void OnEditorContentChanged(object? sender, EventArgs eventArgs)
    {
        _session.MarkDirty();
        UpdateWindowState();
    }

    private void OnEditorStatusChanged(object? sender, EditorStatusChangedEventArgs eventArgs)
    {
        WordCount = eventArgs.WordCount;
        CharacterCount = eventArgs.CharacterCount;
        ZoomPercent = Math.Round(eventArgs.ZoomFactor * 100d);
    }

    private void UpdateWindowState()
    {
        var dirty = _session.IsDirty ? "*" : string.Empty;
        WindowTitle = $"{dirty}{_session.Project.Document.Title} — MERD";
        OnPropertyChanged(nameof(WindowTitle));
    }

    partial void OnSelectedNodeChanged(DocumentNodeViewModel? value)
    {
        OnPropertyChanged(nameof(IsPageSelected));
        NotifyCommandStates();
    }

    private void NotifyCommandStates()
    {
        RenameNodeCommand.NotifyCanExecuteChanged();
        DeleteNodeCommand.NotifyCanExecuteChanged();
        InsertImageCommand.NotifyCanExecuteChanged();
        InsertMathCommand.NotifyCanExecuteChanged();
        InsertDrawingCommand.NotifyCanExecuteChanged();
    }

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "document" : safe;
    }
}
