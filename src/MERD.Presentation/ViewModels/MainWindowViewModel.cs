using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Presentation.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IMerdEditorHost
{
    private readonly DocumentSession _session;
    private readonly DocumentService _documents;
    private readonly ImportExportCoordinator _conversion;
    private readonly IFileDialogService _files;
    private readonly IMessageService _messages;
    private readonly IErrorHandler _errors;
    private readonly IPageEditorGateway _editor;
    private readonly IDocumentStateCoordinator _stateCoordinator;
    private readonly IDocumentRecoveryService _recovery;
    private readonly IMerdWorkspaceNavigator _navigator;
    private readonly IMerdFileDropRouter _fileDrops;

    public MainWindowViewModel(
        DocumentSession session,
        DocumentService documents,
        ImportExportCoordinator conversion,
        IFileDialogService files,
        IMessageService messages,
        IErrorHandler errors,
        IPageEditorGateway editor,
        IDocumentStateCoordinator stateCoordinator,
        IDocumentRecoveryService recovery,
        IMerdWorkspaceNavigator navigator,
        IMerdFileDropRouter fileDrops)
    {
        _session = session;
        _documents = documents;
        _conversion = conversion;
        _files = files;
        _messages = messages;
        _errors = errors;
        _editor = editor;
        _stateCoordinator = stateCoordinator;
        _recovery = recovery;
        _navigator = navigator;
        _fileDrops = fileDrops;

        _session.StateChanged += (_, _) => UpdateWindowState();
        _editor.ContentChanged += (_, _) =>
        {
            _session.NotifyPendingEditorChanges();
            UpdateWindowState();
        };
        _editor.SnapshotCommitted += (_, snapshot) =>
        {
            var result = _session.Execute(
                new ReplacePageContentCommand(snapshot.PageContentId, snapshot.Content));
            if (!result.Succeeded)
            {
                _errors.Report(
                    new InvalidDataException(result.Error ?? "The editor snapshot could not be committed."),
                    "commit editor snapshot");
            }
        };
        _editor.StatusChanged += OnEditorStatusChanged;
        _navigator.NavigationChanged += OnNavigationChanged;

        NewCommand = Wrap(NewAsync, "create a new document");
        OpenCommand = Wrap(OpenAsync, "open a document");
        SaveCommand = Wrap(async () => { await SaveAsync(); }, "save the document");
        SaveAsCommand = Wrap(SaveAsAsync, "save the document under a new name");
        ImportCommand = Wrap(ImportAsync, "import a document");
        EditorCommand = new RelayCommand<string>(command =>
        {
            if (!string.IsNullOrWhiteSpace(command)) _editor.ExecuteCommand(command);
        });

        UpdateWindowState();
    }

    public IReadOnlyList<string> ParagraphRoles { get; } =
        ["Normal", "Title", "Heading 1", "Heading 2", "Heading 3", "Quote", "Caption"];
    public IReadOnlyList<string> FontFamilies { get; } =
        ["Arial", "Calibri", "Cambria", "Cascadia Mono", "Georgia", "Inter", "Segoe UI", "Times New Roman"];
    public IReadOnlyList<double> FontSizes { get; } =
        [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 64, 72];
    public IReadOnlyList<double> ZoomLevels { get; } = [25, 50, 75, 85, 100, 125, 150, 175, 200];

    public IAsyncRelayCommand NewCommand { get; }
    public IAsyncRelayCommand OpenCommand { get; }
    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand SaveAsCommand { get; }
    public IAsyncRelayCommand ImportCommand { get; }
    public IRelayCommand<string> EditorCommand { get; }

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

    public bool IsPageSelected => _navigator.IsPageSelected;

    public async Task InitializeAsync()
    {
        var pageId = _session.CurrentPageNodeId ?? _session.Snapshot.FindFirstPage()?.Id;
        await _navigator.NavigateAsync(pageId);
    }

    public async Task<bool> ConfirmPendingChangesAsync()
    {
        await _stateCoordinator.FlushAsync();
        if (!_session.IsDirty) return true;
        var choice = await _messages.AskSaveChangesAsync();
        if (choice == UnsavedChangesChoice.Save) return await SaveAsync();
        if (choice == UnsavedChangesChoice.Discard)
        {
            await _recovery.DeleteAsync(_session.Snapshot.DocumentId);
            return true;
        }
        return false;
    }

    public async Task HandleDroppedFileAsync(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".merd")
        {
            if (await ConfirmPendingChangesAsync()) await OpenPathAsync(path);
        }
        else if (_conversion.ImportExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            if (await ConfirmPendingChangesAsync()) await ImportPathAsync(path);
        }
        else if (!await _fileDrops.HandleAsync(path))
        {
            await _messages.ShowInfoAsync($"Unsupported format: {extension}.");
        }
    }

    public void SetZoom(double percent)
    {
        ZoomPercent = ZoomLevels.OrderBy(level => Math.Abs(level - percent)).First();
        _editor.SetZoom(ZoomPercent / 100d);
    }

    public void SetFontFamily(string value)
    {
        SelectedFontFamily = value;
        _editor.ExecuteCommand("setFontFamily", value);
    }

    public void SetFontSize(double value)
    {
        SelectedFontSize = value;
        _editor.ExecuteCommand("setFontSize", value);
    }

    public void SetParagraphRole(string value)
    {
        SelectedParagraphRole = value;
        _editor.ExecuteCommand("setParagraphRole", value);
    }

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

    void IMerdEditorHost.InsertContent(
        JsonObject node,
        JsonObject? assets,
        MerdEditorInsertionPlacement placement)
        => _editor.InsertContent(node, assets, placement);

    void IMerdEditorHost.ExecuteEditorCommand(string command, object? argument)
        => _editor.ExecuteCommand(command, argument);

    private AsyncRelayCommand Wrap(Func<Task> action, string operation)
        => new(() => _errors.RunAsync(operation, action));

    private async Task NewAsync()
    {
        if (!await ConfirmPendingChangesAsync()) return;
        _documents.New();
        await _navigator.NavigateAsync(_session.CurrentPageNodeId ?? _session.Snapshot.FindFirstPage()?.Id);
        StatusText = "New document";
    }

    private async Task OpenAsync()
    {
        var path = await _files.OpenProjectAsync();
        if (path is null || !await ConfirmPendingChangesAsync()) return;
        await OpenPathAsync(path);
    }

    private async Task OpenPathAsync(string path)
    {
        IsBusy = true;
        try
        {
            var result = await _documents.OpenAsync(path);
            if (!result.Succeeded)
            {
                await _messages.ShowErrorAsync(result.Error ?? "Could not open the document.");
                return;
            }
            await _navigator.NavigateAsync(_session.CurrentPageNodeId ?? _session.Snapshot.FindFirstPage()?.Id);
            StatusText = "Document opened";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> SaveAsync()
    {
        await _stateCoordinator.FlushAsync();
        var path = _session.CurrentPath
                   ?? await _files.SaveProjectAsync(SafeFileName(_session.Snapshot.Title) + ".merd");
        if (path is null) return false;
        IsBusy = true;
        try
        {
            var result = await _documents.SaveAsync(path);
            if (!result.Succeeded)
            {
                await _messages.ShowErrorAsync(result.Error ?? "Could not save the document.");
                return false;
            }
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
        var path = await _files.SaveProjectAsync(SafeFileName(_session.Snapshot.Title) + ".merd");
        if (path is null) return;
        await _stateCoordinator.FlushAsync();
        var result = await _documents.SaveAsync(path);
        if (!result.Succeeded) await _messages.ShowErrorAsync(result.Error ?? "Could not save the document.");
        else StatusText = "Document saved";
    }

    private async Task ImportAsync()
    {
        var extensions = _conversion.ImportExtensions;
        if (extensions.Count == 0)
        {
            await _messages.ShowInfoAsync("No importer is available.");
            return;
        }
        var path = await _files.OpenFileAsync(
            "Import document",
            [new FileDialogFilter("Supported documents", extensions)]);
        if (path is null || !await ConfirmPendingChangesAsync()) return;
        await ImportPathAsync(path);
    }

    private async Task ImportPathAsync(string path)
    {
        IsBusy = true;
        try
        {
            var result = await _conversion.ImportAsync(path);
            if (!result.Succeeded)
            {
                await _messages.ShowErrorAsync(result.Error ?? "Could not import the document.");
                return;
            }
            await _navigator.NavigateAsync(_session.CurrentPageNodeId ?? _session.Snapshot.FindFirstPage()?.Id);
            StatusText = "Imported — save as .merd";
        }
        finally
        {
            IsBusy = false;
        }
    }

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

    private void OnNavigationChanged(object? sender, MerdWorkspaceNavigationChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsPageSelected));
        if (e.IsPage)
        {
            StatusText = e.Title ?? "Page";
            return;
        }
        WordCount = 0;
        CharacterCount = 0;
        CanUndo = false;
        CanRedo = false;
        IsBold = false;
        IsItalic = false;
        IsUnderline = false;
        IsStrike = false;
        StatusText = e.NodeId is null ? "No page" : $"{e.Title} — chapter";
    }

    private void UpdateWindowState()
    {
        var title = _session.CurrentPath is { Length: > 0 } path
            ? Path.GetFileNameWithoutExtension(path)
            : _session.Snapshot.Title;
        if (string.IsNullOrWhiteSpace(title)) title = "Untitled document";
        WindowTitle = $"{(_session.IsDirty ? "*" : string.Empty)}{title} — MERD";
    }

    private static string DisplayRole(string value) => value switch
    {
        "title" => "Title",
        "heading1" => "Heading 1",
        "heading2" => "Heading 2",
        "heading3" => "Heading 3",
        "quote" => "Quote",
        "caption" => "Caption",
        _ => "Normal"
    };

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "document" : safe;
    }
}
