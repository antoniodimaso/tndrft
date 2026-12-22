using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Domain.Styling;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;
using tndrft.Presentation.Services;

namespace tndrft.Presentation.ViewModels;

public sealed record MainWindowViewModelDependencies(
    DocumentSession Session,
    MainWindowDocumentWorkflow Workflow,
    MainWindowEditorBinding EditorBinding,
    IErrorHandler Errors,
    ProductIdentity ProductIdentity);

public sealed record ParagraphRoleOption(ParagraphRole Role, string Label);

public sealed partial class MainWindowViewModel : ObservableObject, IEditorHost, IDisposable
{
    private readonly DocumentSession _session;
    private readonly MainWindowDocumentWorkflow _workflow;
    private readonly MainWindowEditorBinding _editorBinding;
    private readonly IErrorHandler _errors;
    private readonly string _productDisplayName;
    private bool _disposed;

    public MainWindowViewModel(MainWindowViewModelDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        _session = dependencies.Session;
        _workflow = dependencies.Workflow;
        _editorBinding = dependencies.EditorBinding;
        _errors = dependencies.Errors;
        _productDisplayName = dependencies.ProductIdentity.DisplayName;
        _session.StateChanged += OnSessionStateChanged;
        _workflow.VisualStateChanged += OnWorkflowVisualStateChanged;
        _editorBinding.StatusChanged += OnEditorStatusChanged;
        _editorBinding.NavigationChanged += OnNavigationChanged;

        NewCommand = Wrap(_workflow.NewAsync, "create a new document");
        OpenCommand = Wrap(_workflow.OpenAsync, "open a document");
        SaveCommand = Wrap(async () => { await _workflow.SaveAsync().ConfigureAwait(true); }, "save the document");
        SaveAsCommand = Wrap(_workflow.SaveAsAsync, "save the document under a new name");
        ImportCommand = Wrap(_workflow.ImportAsync, "import a document");
        EditorActionCommand = new RelayCommand<EditorAction?>(action =>
        {
            if (action is { } value) _editorBinding.ExecuteCommand(new EditorCommand.Perform(value));
        });

        IsBusy = _workflow.IsBusy;
        StatusText = _workflow.StatusText;
        PackageStatusText = FormatPackageStatus(_session.PackageStatus);
        UpdateWindowState();
    }

    public IReadOnlyList<ParagraphRoleOption> ParagraphRoles { get; } =
    [
        new(ParagraphRole.Normal, "Normal"),
        new(ParagraphRole.Title, "Title"),
        new(ParagraphRole.Heading1, "Heading 1"),
        new(ParagraphRole.Heading2, "Heading 2"),
        new(ParagraphRole.Heading3, "Heading 3"),
        new(ParagraphRole.Quote, "Quote"),
        new(ParagraphRole.Caption, "Caption")
    ];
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
    public IRelayCommand<EditorAction?> EditorActionCommand { get; }

    [ObservableProperty] private string _windowTitle = string.Empty;
    [ObservableProperty] private string _statusText = "Ready";
    [ObservableProperty] private string _packageStatusText = "Working copy saved";
    [ObservableProperty] private int _wordCount;
    [ObservableProperty] private int _characterCount;
    [ObservableProperty] private double _zoomPercent = 100;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool? _isBold;
    [ObservableProperty] private bool? _isItalic;
    [ObservableProperty] private bool? _isUnderline;
    [ObservableProperty] private bool? _isStrike;
    [ObservableProperty] private bool? _isAlignLeft = true;
    [ObservableProperty] private bool? _isAlignCenter = false;
    [ObservableProperty] private bool? _isAlignRight = false;
    [ObservableProperty] private bool? _isBulletList;
    [ObservableProperty] private bool? _isOrderedList;
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _canRedo;
    [ObservableProperty] private ParagraphRole? _selectedParagraphRole = ParagraphRole.Normal;
    [ObservableProperty] private string? _selectedFontFamily = "Segoe UI";
    [ObservableProperty] private double? _selectedFontSize = 11;
    [ObservableProperty] private string? _selectedTextColor = "#202020";
    [ObservableProperty] private string? _selectedHighlightColor;

    public bool IsPageSelected => _editorBinding.IsPageSelected;

    public Task InitializeAsync() => _workflow.InitializeAsync();
    public Task<bool> ConfirmPendingChangesAsync() => _workflow.ConfirmPendingChangesAsync();
    public Task HandleDroppedFileAsync(string path) => _workflow.HandleDroppedFileAsync(path);

    public void SetZoom(double percent)
    {
        ZoomPercent = ZoomLevels.OrderBy(level => Math.Abs(level - percent)).First();
        _editorBinding.SetZoom(ZoomPercent / 100d);
    }

    public void SetFontFamily(string value)
    {
        SelectedFontFamily = value;
        _editorBinding.ExecuteCommand(new EditorCommand.SetFontFamily(value));
    }

    public void SetFontSize(double value)
    {
        SelectedFontSize = value;
        _editorBinding.ExecuteCommand(new EditorCommand.SetFontSize(value));
    }

    public void SetParagraphRole(ParagraphRole value)
    {
        SelectedParagraphRole = value;
        _editorBinding.ExecuteCommand(new EditorCommand.SetParagraphRole(value));
    }

    public void SetTextColor(string value)
    {
        SelectedTextColor = value;
        _editorBinding.ExecuteCommand(new EditorCommand.SetTextColor(value));
    }

    public void SetHighlight(string? value)
    {
        SelectedHighlightColor = value;
        _editorBinding.ExecuteCommand(new EditorCommand.SetHighlight(value));
    }

    void IEditorHost.InsertContent(
        JsonObject node,
        JsonObject? assets,
        EditorInsertionPlacement placement)
        => _editorBinding.InsertContent(node, assets, placement);

    void IEditorHost.ExecuteEditorCommand(string command, object? argument)
        => _editorBinding.ExecutePluginCommand(command, argument);

    private AsyncRelayCommand Wrap(Func<Task> action, string operation)
        => new(() => _errors.RunAsync(operation, action));

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        PackageStatusText = FormatPackageStatus(_session.PackageStatus);
        UpdateWindowState();
    }

    private void OnWorkflowVisualStateChanged(object? sender, EventArgs e)
    {
        IsBusy = _workflow.IsBusy;
        StatusText = _workflow.StatusText;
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
        SelectedParagraphRole = e.ParagraphRole == ParagraphRole.Code ? ParagraphRole.Normal : e.ParagraphRole;
        SelectedFontFamily = e.FontFamily;
        SelectedFontSize = e.FontSize;
        SelectedTextColor = e.Foreground;
        SelectedHighlightColor = string.IsNullOrWhiteSpace(e.Highlight) ? null : e.Highlight;
        IsAlignLeft = e.Alignment is null ? null : e.Alignment == "left";
        IsAlignCenter = e.Alignment is null ? null : e.Alignment == "center";
        IsAlignRight = e.Alignment is null ? null : e.Alignment == "right";
        IsBulletList = e.BulletList;
        IsOrderedList = e.OrderedList;
    }

    private void OnNavigationChanged(object? sender, WorkspaceNavigationChangedEventArgs e)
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
        IsAlignLeft = false;
        IsAlignCenter = false;
        IsAlignRight = false;
        IsBulletList = false;
        IsOrderedList = false;
        StatusText = e.NodeId is null ? "No page" : $"{e.Title} — chapter";
    }

    private void UpdateWindowState()
    {
        var title = _session.CurrentPath is { Length: > 0 } path
            ? Path.GetFileNameWithoutExtension(path)
            : _session.Snapshot.Title;
        if (string.IsNullOrWhiteSpace(title)) title = "Untitled document";
        WindowTitle = $"{(_session.IsDirty ? "*" : string.Empty)}{title} — {_productDisplayName}";
    }

    private static string FormatPackageStatus(PackagePublicationStatus status) => status switch
    {
        PackagePublicationStatus.WorkingCopySaved => "Working copy saved",
        PackagePublicationStatus.Updating => "Package updating",
        PackagePublicationStatus.Updated => "Package updated",
        PackagePublicationStatus.NotUpdated => "Package not updated",
        PackagePublicationStatus.Error => "Package publication error",
        _ => "Working copy saved"
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.StateChanged -= OnSessionStateChanged;
        _workflow.VisualStateChanged -= OnWorkflowVisualStateChanged;
        _editorBinding.StatusChanged -= OnEditorStatusChanged;
        _editorBinding.NavigationChanged -= OnNavigationChanged;
        _editorBinding.Dispose();
        GC.SuppressFinalize(this);
    }
}
