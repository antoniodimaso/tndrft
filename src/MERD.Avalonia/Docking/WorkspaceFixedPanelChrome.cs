using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Host chrome for required workspace-edge panels. Movement is constrained by
/// generic capabilities and keeps Dock.Avalonia out of panel code.
/// </summary>
internal sealed class WorkspaceFixedPanelChrome : WorkspacePanelChrome
{
    private readonly Control _content;
    private readonly WorkspacePanelActionButton _menuButton;
    private WorkspacePanelHeader? _header;

    public event EventHandler? ToggleContentRequested;
    public event EventHandler<WorkspacePanelHeaderDragEventArgs>? DragStarted;
    public event EventHandler<WorkspacePanelHeaderDragEventArgs>? DragCompleted;

    public WorkspaceFixedPanelChrome(string title, Control content)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        Title = title;
        IsMovable = true;
        _menuButton = new WorkspacePanelActionButton
        {
            Content = new Image
            {
                Width = 14,
                Height = 14,
                Source = new global::Avalonia.Media.Imaging.Bitmap(
                    global::Avalonia.Platform.AssetLoader.Open(
                        new Uri("avares://MERD/Assets/Workspace/collapse.png")))
            }
        };
        _menuButton.Click += (_, _) => ToggleContentRequested?.Invoke(this, EventArgs.Empty);
        HeaderActions = _menuButton;
        Content = _content;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_header is not null)
        {
            _header.DragStarted -= OnDragStarted;
            _header.DragCompleted -= OnDragCompleted;
        }
        base.OnApplyTemplate(e);
        _header = e.NameScope.Find<WorkspacePanelHeader>("PART_Header");
        if (_header is null) return;
        _header.IsHostManagedDrag = true;
        _header.DragStarted += OnDragStarted;
        _header.DragCompleted += OnDragCompleted;
    }

    private void OnDragStarted(object? sender, WorkspacePanelHeaderDragEventArgs e)
        => DragStarted?.Invoke(this, e);

    private void OnDragCompleted(object? sender, WorkspacePanelHeaderDragEventArgs e)
        => DragCompleted?.Invoke(this, e);

    public void CancelDrag() => _header?.CancelInteraction();

    public void SetContentCollapsed(bool collapsed)
    {
        _content.IsVisible = !collapsed;
        _menuButton.Content = new Image
        {
            Width = 14,
            Height = 14,
            Source = new global::Avalonia.Media.Imaging.Bitmap(
                global::Avalonia.Platform.AssetLoader.Open(new Uri(
                    collapsed
                        ? "avares://MERD/Assets/Workspace/expand.png"
                        : "avares://MERD/Assets/Workspace/collapse.png")))
        };
    }
}
