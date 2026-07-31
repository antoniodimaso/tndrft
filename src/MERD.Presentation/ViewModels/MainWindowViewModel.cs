using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Domain.Blocks;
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
    private bool _navigating;
    private Guid? _displayedPageId;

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
        InsertDrawingCommand = new RelayCommand(() => _editor.InsertDrawing(new DrawingBlock()), () => IsPageSelected);
        EditorCommand = new RelayCommand<string>(command =>
        {
            if (!string.IsNullOrWhiteSpace(command)) _editor.ExecuteCommand(command);
        });

        RebuildTree();
        UpdateWindowState();
    }

    public ObservableCollection<DocumentNodeViewModel> RootNodes { get; } = [];
    public IReadOnlyList<string> ParagraphRoles { get; } = ["Normal", "Title", "Heading 1", "Heading 2", "Heading 3", "Quote", "Code", "Caption"];
    public IReadOnlyList<string> FontFamilies { get; } = ["Arial", "Calibri", "Cambria", "Cascadia Mono", "Georgia", "Inter", "Segoe UI", "Times New Roman"];
    public IReadOnlyList<double> FontSizes { get; } = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 64, 72];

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
    public IRelayCommand InsertDrawingCommand { get; }
    public IRelayCommand<string> EditorCommand { get; }

    [ObservableProperty] private DocumentNodeViewModel? _selectedNode;
    [ObservableProperty] private string _windowTitle = "MERD";
    [ObservableProperty] private string _statusText = "Ready";
    [ObservableProperty] private int _wordCount;
    [ObservableProperty] private int _characterCount;
    [ObservableProperty] private double _zoomPercent = 100;
    [ObservableProperty] private bool _isNavigationVisible = true;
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

    public async Task InitializeAsync()
    {
        var candidate = await _autosave.FindLatestAsync();
        if (candidate is not null && await _messages.ConfirmAsync("MERD found a recoverable autosave. Recover it?"))
        {
            var result = await _documents.RecoverAsync(candidate.Path, candidate.OriginalPath);
            if (!result.Succeeded)
                await _messages.ShowErrorAsync(result.Error ?? "Autosave recovery failed.");
            else
                StatusText = "Recovered autosave";
        }

        RebuildTree(_session.Project.Document.FindFirstPage()?.Id);
        await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
    }

    public async Task<bool> RequestCloseAsync()
    {
        await _editor.FlushAsync();
        if (!_session.IsDirty) return true;
        if (await _messages.ConfirmAsync("Save the document before closing?")) return await SaveAsync();
        return await _messages.ConfirmAsync("Discard the unsaved changes and close?");
    }

    public async Task NavigateAsync(DocumentNodeViewModel? target)
    {
        if (_navigating || (target == SelectedNode && target?.Id == _displayedPageId)) return;
        _navigating = true;
        try
        {
            await _editor.FlushAsync();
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
        finally { _navigating = false; }
        await Task.CompletedTask;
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
        else await _messages.ShowInfoAsync($"Unsupported format: {extension}");
    }

    public async Task AutosaveAsync()
    {
        try
        {
            await _editor.FlushAsync();
            if (await _autosave.SaveIfNeededAsync()) StatusText = "Autosaved";
        }
        catch (Exception ex)
        {
            _errors.Report(ex, "autosave", false);
            StatusText = "Autosave failed; see logs";
        }
    }

    public void SetZoom(double percent)
    {
        ZoomPercent = Math.Clamp(percent, 50, 200);
        _editor.SetZoom(ZoomPercent / 100d);
    }

    public void ToggleNavigation() => IsNavigationVisible = !IsNavigationVisible;
    public void SetFontFamily(string value) { SelectedFontFamily = value; _editor.ExecuteCommand("setFontFamily", value); }
    public void SetFontSize(double value) { SelectedFontSize = value; _editor.ExecuteCommand("setFontSize", value); }
    public void SetParagraphRole(string value) { SelectedParagraphRole = value; _editor.ExecuteCommand("setParagraphRole", value); }
    public void SetTextColor(string value)
    {
        SelectedTextColor = value;
        _editor.ExecuteCommand("setColor", value);
    }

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
            if (!result.Succeeded) { await _messages.ShowErrorAsync(result.Error ?? "Open failed."); return; }
            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
            StatusText = "Document opened";
        }
        finally { IsBusy = false; }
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
            if (!result.Succeeded) { await _messages.ShowErrorAsync(result.Error ?? "Save failed."); return false; }
            await _autosave.DeleteCurrentAsync();
            StatusText = "Document saved";
            return true;
        }
        finally { IsBusy = false; }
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
            if (!result.Succeeded) { await _messages.ShowErrorAsync(result.Error ?? "Import failed."); return; }
            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
            StatusText = "Imported; save as .merd";
        }
        finally { IsBusy = false; }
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
        if (SelectedNode is null) return;
        var title = await _messages.PromptAsync("New name:", SelectedNode.Title);
        if (title is not null && _structure.Rename(SelectedNode.Model, title))
        {
            SelectedNode.Title = SelectedNode.Model.Title;
            UpdateWindowState();
        }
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
        RootNodes.Clear();
        for (var index = 0; index < _session.Project.Document.Nodes.Count; index++)
        {
            var node = _session.Project.Document.Nodes[index];
            RootNodes.Add(new DocumentNodeViewModel(
                node,
                isLastSibling: index == _session.Project.Document.Nodes.Count - 1));
        }
        SelectedNode = FindViewModel(desiredId);
        NotifyCommandStates();
        UpdateWindowState();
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

    private void UpdateWindowState()
        => WindowTitle = $"{(_session.IsDirty ? "*" : string.Empty)}{_session.Project.Document.Title} — MERD";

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
