using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.ImportExport.Docx;
using MERD.ImportExport.Markdown;
using MERD.ImportExport.Pdf;
using MERD.Infrastructure.Platform;
using MERD.Infrastructure.Storage;
using MERD.Presentation.ViewModels;

namespace MERD.Avalonia.Views;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly MainWindowViewModel _viewModel;
    private readonly UiThemeService _themeService;
    private readonly AvaloniaDialogService _dialogs;
    private readonly ApplicationErrorHandler _errors;
    private readonly NativeWebEditorGateway _editorGateway;
    private readonly DispatcherTimer _autosaveTimer;
    private readonly DispatcherTimer _editorThemeTimer;
    private bool _allowClose;
    private bool _closePromptActive;
    private bool _syncingToolbar = true;
    private bool _colorPickersReady;
    private double _navigationWidth = 260;
    private bool _started;
    private bool _disposed;
    private DocumentNodeViewModel? _dragCandidate;
    private DocumentNodeViewModel? _dragSource;
    private DocumentNodeViewModel? _dropTarget;
    private TreeViewItem? _dropTargetItem;
    private DocumentNodeMovePlacement _dropPlacement = DocumentNodeMovePlacement.Root;
    private Point _dragStart;
    private bool _canDrop;

    public MainWindow()
    {
        InitializeComponent();
        RegisterDocumentTreePointerHandlers();

        _themeService = new UiThemeService();
        _themeService.ApplyStoredTheme();
        UpdateThemeMenuHeaders();

        var paths = new AppPaths();
        _dialogs = new AvaloniaDialogService(this);
        _errors = new ApplicationErrorHandler(_dialogs, paths);
        _editorGateway = new NativeWebEditorGateway(_errors);
        _editorThemeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _editorThemeTimer.Tick += OnEditorThemeTimerTick;
        _themeService.ThemeChanged += OnThemeChanged;

        var session = new DocumentSession();
        var repository = new MerdPackageRepository();
        var clock = new SystemClock();
        var autosaveStore = new AutosaveStore(paths, repository);
        var documents = new DocumentService(session, repository, clock);
        var structure = new DocumentStructureService(session);
        var assets = new AssetService(session);
        var autosave = new AutosaveCoordinator(session, autosaveStore, clock);
        IDocumentImporter[] importers = [new MarkdownImporter(), new DocxImporter()];
        IDocumentExporter[] exporters = [new MarkdownExporter(), new PdfExporter()];
        var conversion = new ImportExportCoordinator(importers, exporters, session);

        _viewModel = new MainWindowViewModel(
            session,
            documents,
            structure,
            assets,
            conversion,
            autosave,
            _dialogs,
            _dialogs,
            _errors,
            _editorGateway);

        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        SyncToolbarFromViewModel();
        UpdateNavigationLayout();
        _colorPickersReady = true;
        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _autosaveTimer.Tick += async (_, _) => await _errors.RunAsync("autosave", _viewModel.AutosaveAsync, notifyUser: false);

        Dispatcher.UIThread.UnhandledException += OnUnhandledUiException;
        Opened += OnOpened;
        Closed += OnClosed;
    }


    private void RegisterDocumentTreePointerHandlers()
    {
        const RoutingStrategies routes = RoutingStrategies.Bubble;
        DocumentTree.AddHandler(
            InputElement.PointerPressedEvent,
            OnDocumentTreePointerPressed,
            routes,
            handledEventsToo: true);
        DocumentTree.AddHandler(
            InputElement.PointerMovedEvent,
            OnDocumentTreePointerMoved,
            routes,
            handledEventsToo: true);
        DocumentTree.AddHandler(
            InputElement.PointerReleasedEvent,
            OnDocumentTreePointerReleased,
            routes,
            handledEventsToo: true);
        DocumentTree.AddHandler(
            InputElement.PointerCaptureLostEvent,
            OnDocumentTreePointerCaptureLost,
            RoutingStrategies.Direct,
            handledEventsToo: true);
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (_started) return;
        _started = true;
        await _errors.RunAsync("start MERD", async () =>
        {
            _editorGateway.Attach(EditorWebView, EditorAssetLocator.GetEditorUri());
            ApplyEditorTheme();
            await _viewModel.InitializeAsync();
            SyncToolbarFromViewModel();
            _autosaveTimer.Start();
        });
    }

    private void OnClosed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _autosaveTimer.Stop();
        _editorThemeTimer.Stop();
        _editorThemeTimer.Tick -= OnEditorThemeTimerTick;
        Opened -= OnOpened;
        Closed -= OnClosed;
        Dispatcher.UIThread.UnhandledException -= OnUnhandledUiException;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _themeService.ThemeChanged -= OnThemeChanged;
        _editorGateway.Dispose();
        GC.SuppressFinalize(this);
    }


    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var updatesToolbar = e.PropertyName is nameof(MainWindowViewModel.SelectedParagraphRole)
            or nameof(MainWindowViewModel.SelectedFontFamily)
            or nameof(MainWindowViewModel.SelectedFontSize)
            or nameof(MainWindowViewModel.SelectedTextColor)
            or nameof(MainWindowViewModel.SelectedHighlightColor)
            or nameof(MainWindowViewModel.ZoomPercent);
        var updatesNavigation = e.PropertyName is nameof(MainWindowViewModel.IsNavigationVisible);

        if (!updatesToolbar && !updatesNavigation)
        {
            return;
        }

        void ApplyChanges()
        {
            if (updatesToolbar)
            {
                SyncToolbarFromViewModel();
            }

            if (updatesNavigation)
            {
                UpdateNavigationLayout();
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyChanges();
        }
        else
        {
            Dispatcher.UIThread.Post(ApplyChanges);
        }
    }

    private void SyncToolbarFromViewModel()
    {
        _syncingToolbar = true;
        try
        {
            ParagraphRoleBox.SelectedItem = _viewModel.SelectedParagraphRole;
            FontFamilyBox.SelectedItem = _viewModel.SelectedFontFamily;
            FontSizeBox.SelectedItem = _viewModel.SelectedFontSize;
            if (TryParseCssColor(_viewModel.SelectedTextColor, out var textColor))
            {
                TextColorPicker.Color = textColor;
                TextColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(textColor);
            }

            if (TryParseCssColor(_viewModel.SelectedHighlightColor, out var highlightColor))
            {
                HighlightColorPicker.Color = highlightColor;
                HighlightColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(highlightColor);
            }

            ZoomSlider.Value = _viewModel.ZoomPercent;
        }
        finally
        {
            _syncingToolbar = false;
        }
    }

    private void OnUnhandledUiException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _errors.Report(e.Exception, "handle an unexpected UI error");
        if (ApplicationErrorHandler.IsRecoverable(e.Exception))
        {
            e.Handled = true;
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (_closePromptActive)
        {
            return;
        }

        _closePromptActive = true;
        try
        {
            if (!await _viewModel.HasUnsavedChangesAsync())
            {
                _allowClose = true;
                Close();
                return;
            }

            var choice = await _dialogs.ShowSaveBeforeExitAsync();
            var shouldClose = choice switch
            {
                SaveBeforeExitChoice.Save => await _viewModel.SaveBeforeCloseAsync(),
                SaveBeforeExitChoice.Discard => true,
                _ => false
            };

            if (shouldClose)
            {
                _allowClose = true;
                Close();
            }
        }
        catch (Exception exception) when (ApplicationErrorHandler.IsRecoverable(exception))
        {
            _errors.Report(exception, "close MERD");
        }
        finally
        {
            _closePromptActive = false;
        }
    }

    private async void OnDocumentTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DocumentTree.SelectedItem is DocumentNodeViewModel node)
            await _errors.RunAsync("navigate to page", () => _viewModel.NavigateAsync(node));
    }

    private void OnDocumentTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(DocumentTree);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var position = e.GetPosition(DocumentTree);
        var item = FindTreeViewItemAt(position);
        if (item?.DataContext is not DocumentNodeViewModel node)
        {
            ResetTreeDrag();
            return;
        }

        _dragCandidate = node;
        _dragStart = position;
    }

    private void OnDocumentTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragCandidate is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(DocumentTree).Properties.IsLeftButtonPressed)
        {
            ResetTreeDrag();
            return;
        }

        if (_dragSource is null)
        {
            var position = e.GetPosition(DocumentTree);
            var delta = position - _dragStart;
            if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5)
            {
                return;
            }

            _dragSource = _dragCandidate;
            e.Pointer.Capture(DocumentTree);
        }

        UpdateTreeDropTarget(FindTreeViewItemAt(e.GetPosition(DocumentTree)), e);
        e.Handled = true;
    }

    private async void OnDocumentTreePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var source = _dragSource;
        var target = _dropTarget;
        var placement = _dropPlacement;
        var canDrop = _canDrop;
        e.Pointer.Capture(null);
        ResetTreeDrag();

        if (source is null || !canDrop)
        {
            return;
        }

        e.Handled = true;
        await _errors.RunAsync(
            "move document item",
            () => _viewModel.MoveNodeAsync(source, target, placement));
    }

    private void OnDocumentTreePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        => ResetTreeDrag();

    private void UpdateTreeDropTarget(TreeViewItem? item, PointerEventArgs e)
    {
        ClearTreeDropVisual();

        var position = e.GetPosition(DocumentTree);
        if (position.X < 0 || position.Y < 0 ||
            position.X > DocumentTree.Bounds.Width || position.Y > DocumentTree.Bounds.Height)
        {
            _dropTarget = null;
            _dropTargetItem = null;
            _dropPlacement = DocumentNodeMovePlacement.Root;
            _canDrop = false;
            return;
        }

        _dropTargetItem = item;
        _dropTarget = item?.DataContext as DocumentNodeViewModel;
        _dropPlacement = DetermineDropPlacement(item, _dropTarget, e);
        _canDrop = _dragSource is not null &&
                   _viewModel.CanMoveNode(_dragSource, _dropTarget, _dropPlacement);

        if (!_canDrop)
        {
            return;
        }

        if (_dropTargetItem is null)
        {
            DocumentTree.Classes.Add("drag-root");
            return;
        }

        _dropTargetItem.Classes.Add(_dropPlacement switch
        {
            DocumentNodeMovePlacement.Before => "drag-before",
            DocumentNodeMovePlacement.Inside => "drag-inside",
            DocumentNodeMovePlacement.After => "drag-after",
            _ => "drag-inside"
        });
    }

    private static DocumentNodeMovePlacement DetermineDropPlacement(
        TreeViewItem? item,
        DocumentNodeViewModel? target,
        PointerEventArgs e)
    {
        if (item is null || target is null)
        {
            return DocumentNodeMovePlacement.Root;
        }

        var height = Math.Max(item.Bounds.Height, 1);
        var y = e.GetPosition(item).Y;
        if (target.IsContainer && y >= height * 0.25 && y <= height * 0.75)
        {
            return DocumentNodeMovePlacement.Inside;
        }

        return y < height / 2
            ? DocumentNodeMovePlacement.Before
            : DocumentNodeMovePlacement.After;
    }

    private TreeViewItem? FindTreeViewItemAt(Point position)
    {
        foreach (var element in DocumentTree.GetInputElementsAt(position))
        {
            if (element is TreeViewItem item)
            {
                return item;
            }

            if (element is Control control && control.FindAncestorOfType<TreeViewItem>() is { } ancestor)
            {
                return ancestor;
            }
        }

        return null;
    }

    private void ResetTreeDrag()
    {
        ClearTreeDropVisual();
        _dragCandidate = null;
        _dragSource = null;
        _dropTarget = null;
        _dropTargetItem = null;
        _dropPlacement = DocumentNodeMovePlacement.Root;
        _canDrop = false;
    }

    private void ClearTreeDropVisual()
    {
        if (_dropTargetItem is not null)
        {
            _dropTargetItem.Classes.Remove("drag-before");
            _dropTargetItem.Classes.Remove("drag-inside");
            _dropTargetItem.Classes.Remove("drag-after");
        }

        DocumentTree.Classes.Remove("drag-root");
    }

    private void OnParagraphRoleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && ParagraphRoleBox.SelectedItem is string value)
            _viewModel.SetParagraphRole(value);
    }

    private void OnFontFamilyChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && FontFamilyBox.SelectedItem is string value)
            _viewModel.SetFontFamily(value);
    }

    private void OnFontSizeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_syncingToolbar && FontSizeBox.SelectedItem is double value)
            _viewModel.SetFontSize(value);
    }

    private void OnTextColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_colorPickersReady && !_syncingToolbar)
        {
            TextColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(e.NewColor);
            _viewModel.SetTextColor(ToCssColor(e.NewColor));
        }
    }

    private void OnHighlightColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (_colorPickersReady && !_syncingToolbar)
        {
            HighlightColorSwatch.Background = new global::Avalonia.Media.SolidColorBrush(e.NewColor);
            _viewModel.SetHighlight(ToCssColor(e.NewColor));
        }
    }


    private void OnClearHighlightClick(object? sender, RoutedEventArgs e)
        => _viewModel.SetHighlight(null);

    private static string ToCssColor(global::Avalonia.Media.Color color)
        => FormattableString.Invariant($"#{color.R:X2}{color.G:X2}{color.B:X2}");

    private static bool TryParseCssColor(string? value, out global::Avalonia.Media.Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var hex = value.Trim().TrimStart('#');
        if (hex.Length != 6 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var rgb))
        {
            return false;
        }

        color = global::Avalonia.Media.Color.FromRgb(
            (byte)((rgb >> 16) & 0xFF),
            (byte)((rgb >> 8) & 0xFF),
            (byte)(rgb & 0xFF));
        return true;
    }

    private void OnZoomChanged(object? sender, global::Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_syncingToolbar) _viewModel.SetZoom(e.NewValue);
    }

    private void OnZoom100Click(object? sender, RoutedEventArgs e) => _viewModel.SetZoom(100);

    private void OnToggleNavigatorClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.IsNavigationVisible)
        {
            RememberNavigationWidth();
        }

        _viewModel.ToggleNavigation();
        UpdateNavigationLayout();
    }

    private void RememberNavigationWidth()
    {
        var actualWidth = WorkspaceGrid.ColumnDefinitions[0].ActualWidth;
        if (actualWidth >= 200)
        {
            _navigationWidth = Math.Clamp(actualWidth, 200, 420);
        }
    }

    private void UpdateNavigationLayout()
    {
        if (_viewModel.IsNavigationVisible)
        {
            WorkspaceGrid.ColumnDefinitions[0].MinWidth = 200;
            WorkspaceGrid.ColumnDefinitions[0].MaxWidth = 420;
            WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(_navigationWidth);
            WorkspaceGrid.ColumnDefinitions[1].Width = new GridLength(5);
        }
        else
        {
            WorkspaceGrid.ColumnDefinitions[0].MinWidth = 0;
            WorkspaceGrid.ColumnDefinitions[0].MaxWidth = 0;
            WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(0);
            WorkspaceGrid.ColumnDefinitions[1].Width = new GridLength(0);
        }
    }


    private void OnModernThemeClick(object? sender, RoutedEventArgs e)
    {
        _themeService.Apply(MerdUiTheme.Modern);
        UpdateThemeMenuHeaders();
    }

    private async void OnCustomizedThemeClick(object? sender, RoutedEventArgs e)
    {
        if (_themeService.HasCustomizedPalette)
        {
            _themeService.Apply(MerdUiTheme.Customized);
            UpdateThemeMenuHeaders();
            return;
        }

        await ShowCustomizationDialogAsync();
    }

    private async void OnCustomizeColorsClick(object? sender, RoutedEventArgs e)
        => await ShowCustomizationDialogAsync();

    private async Task ShowCustomizationDialogAsync()
    {
        var dialog = new UiCustomizationWindow(_themeService);
        await dialog.ShowDialog<bool>(this);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        void Apply()
        {
            UpdateThemeMenuHeaders();
            _editorThemeTimer.Stop();
            _editorThemeTimer.Start();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Apply();
        }
        else
        {
            Dispatcher.UIThread.Post(Apply);
        }
    }

    private void OnEditorThemeTimerTick(object? sender, EventArgs e)
    {
        _editorThemeTimer.Stop();
        ApplyEditorTheme();
    }

    private void ApplyEditorTheme()
        => _editorGateway.SetTheme(_themeService.CreateEditorPalette());

    private void UpdateThemeMenuHeaders()
    {
        ModernThemeMenuItem.Header = _themeService.CurrentTheme == MerdUiTheme.Modern
            ? "✓ Modern"
            : "Modern";
        CustomizedThemeMenuItem.Header = _themeService.CurrentTheme == MerdUiTheme.Customized
            ? "✓ Customized"
            : "Customized";
    }

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

}
