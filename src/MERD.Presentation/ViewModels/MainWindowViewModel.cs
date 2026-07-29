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
        _editor = editor;

        _session.StateChanged += OnSessionStateChanged;
        _editor.ContentChanged += OnEditorContentChanged;
        _editor.StatusChanged += OnEditorStatusChanged;

        NewCommand = new AsyncRelayCommand(NewAsync);
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        SaveAsCommand = new AsyncRelayCommand(SaveAsAsync);
        ImportCommand = new AsyncRelayCommand(ImportAsync);
        ExportPdfCommand = new AsyncRelayCommand(ExportPdfAsync);
        ExportMarkdownCommand = new AsyncRelayCommand(ExportMarkdownAsync);
        AddChapterCommand = new RelayCommand(AddChapter);
        AddSubchapterCommand = new RelayCommand(AddSubchapter);
        AddPageCommand = new RelayCommand(AddPage);
        RenameNodeCommand = new RelayCommand(RenameSelectedNode, () => SelectedNode is not null);
        DeleteNodeCommand = new RelayCommand(DeleteSelectedNode, () => SelectedNode is not null);
        InsertImageCommand = new AsyncRelayCommand(InsertImageAsync, () => SelectedNode?.IsPage == true);
        InsertMathCommand = new RelayCommand(InsertMath, () => SelectedNode?.IsPage == true);
        InsertDrawingCommand = new RelayCommand(InsertDrawing, () => SelectedNode?.IsPage == true);

        RebuildTree();
        UpdateWindowState();
    }

    public ObservableCollection<DocumentNodeViewModel> RootNodes { get; } = [];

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
    private string _statusText = "Pronto";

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
                "MERD ha trovato un salvataggio automatico non chiuso correttamente. Recuperarlo?"))
        {
            var recovery = await _documentService.RecoverAsync(candidate.Path, candidate.OriginalPath).ConfigureAwait(true);
            if (recovery.Succeeded)
            {
                RebuildTree(_session.Project.Document.FindFirstPage()?.Id);
                StatusText = "Documento recuperato dal salvataggio automatico";
            }
            else
            {
                _messages.ShowError(recovery.Error ?? "Recupero automatico non riuscito.");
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

        var save = _messages.Confirm("Il documento contiene modifiche non salvate. Salvarle prima di uscire?", "MERD");
        if (!save)
        {
            return _messages.Confirm("Chiudere comunque e perdere le modifiche?", "MERD");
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
                StatusText = target is null ? "Nessuna pagina selezionata" : "Seleziona una pagina";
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
                _messages.ShowInfo("Seleziona una pagina prima di inserire un’immagine.");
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
                StatusText = "Immagine inserita";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _messages.ShowError(exception.Message);
            }
            return;
        }

        _messages.ShowInfo($"Formato non supportato: {extension}");
    }

    public async Task AutosaveAsync()
    {
        try
        {
            _editor.Flush();
            if (await _autosave.SaveIfNeededAsync().ConfigureAwait(true))
            {
                StatusText = "Salvataggio automatico completato";
            }
        }
        catch (Exception exception)
        {
            StatusText = "Autosave non riuscito: " + exception.Message;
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
        StatusText = "Nuovo documento";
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
                _messages.ShowError(result.Error ?? "Impossibile aprire il documento.");
                return;
            }

            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id)).ConfigureAwait(true);
            StatusText = "Documento aperto";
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
        var result = await _documentService.SaveAsync(path).ConfigureAwait(true);
        IsBusy = false;
        if (!result.Succeeded)
        {
            _messages.ShowError(result.Error ?? "Salvataggio non riuscito.");
            return false;
        }

        await _autosave.DeleteCurrentAsync().ConfigureAwait(true);
        StatusText = "Documento salvato";
        return true;
    }

    private async Task SaveAsAsync()
    {
        _editor.Flush();
        var path = _dialogs.SaveProject(SafeFileName(_session.Project.Document.Title) + ".merd");
        if (path is null)
        {
            return;
        }

        var result = await _documentService.SaveAsync(path).ConfigureAwait(true);
        if (!result.Succeeded)
        {
            _messages.ShowError(result.Error ?? "Salvataggio non riuscito.");
            return;
        }

        StatusText = "Documento salvato con nome";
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
                _messages.ShowError(result.Error ?? "Importazione non riuscita.");
                return;
            }

            RebuildTree();
            await NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id)).ConfigureAwait(true);
            StatusText = "Documento importato; salvalo come file .merd";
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
        var result = await _importExport.ExportAsync(path).ConfigureAwait(true);
        IsBusy = false;
        if (!result.Succeeded)
        {
            _messages.ShowError(result.Error ?? "Esportazione PDF non riuscita.");
            return;
        }

        StatusText = "PDF esportato";
    }

    private async Task ExportMarkdownAsync()
    {
        _editor.Flush();
        var path = _dialogs.SaveMarkdown(SafeFileName(_session.Project.Document.Title) + ".md");
        if (path is null)
        {
            return;
        }

        var result = await _importExport.ExportAsync(path).ConfigureAwait(true);
        if (!result.Succeeded)
        {
            _messages.ShowError(result.Error ?? "Esportazione Markdown non riuscita.");
            return;
        }

        StatusText = "Markdown esportato";
    }

    private void AddChapter()
    {
        var title = _messages.Prompt("Nome del capitolo:", "Nuovo capitolo");
        if (title is null)
        {
            return;
        }

        var node = _structureService.AddChapter(title);
        RebuildTree(node.Id);
        _ = NavigateAsync(FindViewModel(node.Id));
    }

    private void AddSubchapter()
    {
        var title = _messages.Prompt("Nome del sottocapitolo:", "Nuovo sottocapitolo");
        if (title is null)
        {
            return;
        }

        var node = _structureService.AddSubchapter(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        _ = NavigateAsync(FindViewModel(node.Id));
    }

    private void AddPage()
    {
        var title = _messages.Prompt("Nome della pagina:", "Nuova pagina");
        if (title is null)
        {
            return;
        }

        var node = _structureService.AddPage(SelectedNode?.Model, title);
        RebuildTree(node.Id);
        _ = NavigateAsync(FindViewModel(node.Id));
    }

    private void RenameSelectedNode()
    {
        if (SelectedNode is null)
        {
            return;
        }

        var title = _messages.Prompt("Nuovo nome:", SelectedNode.Title);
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

        if (!_messages.Confirm($"Eliminare '{SelectedNode.Title}' e tutto il suo contenuto?"))
        {
            return;
        }

        if (!_structureService.Delete(SelectedNode.Model))
        {
            _messages.ShowInfo("Non è possibile eliminare l'ultima pagina del documento.");
            return;
        }

        RebuildTree();
        _ = NavigateAsync(FindViewModel(_session.Project.Document.FindFirstPage()?.Id));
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
        var latex = _messages.PromptMultiline("Formula LaTeX:", @"f(x) = \frac{x^2 + 1}{x - 3}");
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

        if (_messages.Confirm("Salvare le modifiche correnti prima di continuare?"))
        {
            return await SaveAsync().ConfigureAwait(true);
        }

        return _messages.Confirm("Continuare senza salvare? Le modifiche andranno perse.");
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

    partial void OnSelectedNodeChanged(DocumentNodeViewModel? value) => NotifyCommandStates();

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
        return string.IsNullOrWhiteSpace(safe) ? "documento" : safe;
    }
}
