using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Presentation.ViewModels;

namespace MERD.Avalonia.Views;

public sealed partial class DocumentNavigatorView : UserControl
{
    private readonly MainWindowViewModel _viewModel;
    private readonly IErrorHandler _errors;
    private DocumentNodeViewModel? _dragCandidate;
    private DocumentNodeViewModel? _dragSource;
    private DocumentNodeViewModel? _dropTarget;
    private TreeViewItem? _dropTargetItem;
    private DocumentNodeMovePlacement _dropPlacement = DocumentNodeMovePlacement.Root;
    private Point _dragStart;
    private bool _canDrop;

    public DocumentNavigatorView(MainWindowViewModel viewModel, IErrorHandler errors)
    {
        _viewModel = viewModel;
        _errors = errors;
        InitializeComponent();
        DataContext = viewModel;
        RegisterPointerHandlers();
    }

    private void RegisterPointerHandlers()
    {
        const RoutingStrategies routes = RoutingStrategies.Bubble;
        DocumentTree.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, routes, handledEventsToo: true);
        DocumentTree.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, routes, handledEventsToo: true);
        DocumentTree.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, routes, handledEventsToo: true);
        DocumentTree.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Direct, handledEventsToo: true);
    }

    private async void OnDocumentTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DocumentTree.SelectedItem is DocumentNodeViewModel node)
        {
            await _errors.RunAsync("navigate to page", () => _viewModel.NavigateAsync(node));
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(DocumentTree).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(DocumentTree);
        var item = FindTreeViewItemAt(position);
        if (item?.DataContext is not DocumentNodeViewModel node)
        {
            ResetDrag();
            return;
        }

        _dragCandidate = node;
        _dragStart = position;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragCandidate is null) return;
        if (!e.GetCurrentPoint(DocumentTree).Properties.IsLeftButtonPressed)
        {
            ResetDrag();
            return;
        }

        if (_dragSource is null)
        {
            var position = e.GetPosition(DocumentTree);
            var delta = position - _dragStart;
            if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
            _dragSource = _dragCandidate;
            e.Pointer.Capture(DocumentTree);
        }

        UpdateDropTarget(FindTreeViewItemAt(e.GetPosition(DocumentTree)), e);
        e.Handled = true;
    }

    private async void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var source = _dragSource;
        var target = _dropTarget;
        var placement = _dropPlacement;
        var canDrop = _canDrop;
        e.Pointer.Capture(null);
        ResetDrag();

        if (source is null || !canDrop) return;
        e.Handled = true;
        await _errors.RunAsync("move document item", () => _viewModel.MoveNodeAsync(source, target, placement));
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => ResetDrag();

    private void UpdateDropTarget(TreeViewItem? item, PointerEventArgs e)
    {
        ClearDropVisual();
        var position = e.GetPosition(DocumentTree);
        if (position.X < 0 || position.Y < 0 || position.X > DocumentTree.Bounds.Width || position.Y > DocumentTree.Bounds.Height)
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
        _canDrop = _dragSource is not null && _viewModel.CanMoveNode(_dragSource, _dropTarget, _dropPlacement);
        if (!_canDrop) return;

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

    private static DocumentNodeMovePlacement DetermineDropPlacement(TreeViewItem? item, DocumentNodeViewModel? target, PointerEventArgs e)
    {
        if (item is null || target is null) return DocumentNodeMovePlacement.Root;
        var height = Math.Max(item.Bounds.Height, 1);
        var y = e.GetPosition(item).Y;
        if (target.IsContainer && y >= height * 0.25 && y <= height * 0.75)
        {
            return DocumentNodeMovePlacement.Inside;
        }
        return y < height / 2 ? DocumentNodeMovePlacement.Before : DocumentNodeMovePlacement.After;
    }

    private TreeViewItem? FindTreeViewItemAt(Point position)
    {
        foreach (var element in DocumentTree.GetInputElementsAt(position))
        {
            if (element is TreeViewItem item) return item;
            if (element is Control control && control.FindAncestorOfType<TreeViewItem>() is { } ancestor) return ancestor;
        }
        return null;
    }

    private void ResetDrag()
    {
        ClearDropVisual();
        _dragCandidate = null;
        _dragSource = null;
        _dropTarget = null;
        _dropTargetItem = null;
        _dropPlacement = DocumentNodeMovePlacement.Root;
        _canDrop = false;
    }

    private void ClearDropVisual()
    {
        if (_dropTargetItem is not null)
        {
            _dropTargetItem.Classes.Remove("drag-before");
            _dropTargetItem.Classes.Remove("drag-inside");
            _dropTargetItem.Classes.Remove("drag-after");
        }
        DocumentTree.Classes.Remove("drag-root");
    }
}
