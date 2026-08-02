using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.UI.Contracts;
using MERD.Presentation.ViewModels;
using MERD.Presentation.Abstractions;

namespace MERD.Plugin.Navigation.Views;

public sealed partial class DocumentNavigatorView : UserControl, IToolPanelHeaderActionProvider
{
    private readonly INavigationPanelContext _viewModel;
    private readonly IErrorHandler _errors;
    private DocumentNodeViewModel? _dragCandidate;
    private DocumentNodeViewModel? _dragSource;
    private DocumentNodeViewModel? _dropTarget;
    private TreeViewItem? _dropTargetItem;
    private DocumentNodeMovePlacement _dropPlacement = DocumentNodeMovePlacement.Root;
    private Point _dragStart;
    private bool _canDrop;

    public DocumentNavigatorView(INavigationPanelContext viewModel, IErrorHandler errors)
    {
        _viewModel = viewModel;
        _errors = errors;
        InitializeComponent();
        DataContext = viewModel;
        DocumentTree.ContextMenu = CreateContextMenu();
        RegisterPointerHandlers();
    }

    public Control CreateHeaderAction()
    {
        var button = new Button
        {
            Content = "+",
            MinWidth = 26,
            MinHeight = 24,
            Padding = new Thickness(5, 1),
            Margin = new Thickness(1),
            Flyout = CreateMenuFlyout()
        };
        button.Classes.Add("tool-panel-command");
        ToolTip.SetTip(button, "Create or manage chapters and pages");
        AutomationProperties.SetName(button, "Navigation actions");
        return button;
    }

    private ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();
        foreach (var item in CreateNavigationMenuItems(menuFlyout: false))
        {
            menu.Items.Add(item);
        }
        return menu;
    }

    private MenuFlyout CreateMenuFlyout()
    {
        var menu = new MenuFlyout();
        foreach (var item in CreateNavigationMenuItems(menuFlyout: true))
        {
            menu.Items.Add(item);
        }
        return menu;
    }

    private Control[] CreateNavigationMenuItems(bool menuFlyout)
        =>
        [
            new MenuItem
            {
                Header = "New chapter...",
                Command = _viewModel.AddChapterCommand
            },
            new MenuItem
            {
                Header = "New page...",
                Command = _viewModel.AddPageCommand
            },
            menuFlyout ? new MenuItem { Header = "-" } : new Separator(),
            new MenuItem
            {
                Header = "Rename selected...",
                Command = _viewModel.RenameNodeCommand
            },
            new MenuItem
            {
                Header = "Delete selected...",
                Command = _viewModel.DeleteNodeCommand
            }
        ];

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
        var point = e.GetCurrentPoint(DocumentTree);
        var item = FindTreeViewItemAt(e.GetPosition(DocumentTree));

        if (point.Properties.IsRightButtonPressed)
        {
            ResetDrag();
            if (item?.DataContext is DocumentNodeViewModel contextNode)
            {
                DocumentTree.SelectedItem = contextNode;
                _viewModel.SelectedNode = contextNode;
            }
            else
            {
                ClearNavigationSelection();
            }
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (item?.DataContext is not DocumentNodeViewModel node)
        {
            ResetDrag();
            ClearNavigationSelection();
            e.Handled = true;
            return;
        }

        _dragCandidate = node;
        _dragStart = e.GetPosition(DocumentTree);
    }

    private void ClearNavigationSelection()
    {
        DocumentTree.SelectedItem = null;
        _viewModel.SelectedNode = null;
        _ = _errors.RunAsync("navigate to document root", () => _viewModel.NavigateAsync(null));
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
