using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Host chrome for required, non-movable workspace panels. It intentionally uses
/// only generic descriptor capabilities and keeps Dock.Avalonia out of panel code.
/// </summary>
internal sealed class WorkspaceFixedPanelChrome : WorkspacePanelChrome
{
    private readonly Control _content;
    private readonly WorkspacePanelActionButton _menuButton;

    public WorkspaceFixedPanelChrome(string title, Control content)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        Title = title;
        IsMovable = false;
        _menuButton = new WorkspacePanelActionButton
        {
            Content = new Image
            {
                Source = new global::Avalonia.Media.Imaging.Bitmap(
                    global::Avalonia.Platform.AssetLoader.Open(
                        new Uri("avares://MERD/Assets/Workspace/collapse.png")))
            }
        };
        HeaderActions = _menuButton;
        Content = _content;
    }

    public void SetFlyout(FlyoutBase? flyout) => _menuButton.Flyout = flyout;

    public void SetContentCollapsed(bool collapsed)
    {
        _content.IsVisible = !collapsed;
        _menuButton.Content = new Image
        {
            Source = new global::Avalonia.Media.Imaging.Bitmap(
                global::Avalonia.Platform.AssetLoader.Open(new Uri(
                    collapsed
                        ? "avares://MERD/Assets/Workspace/expand.png"
                        : "avares://MERD/Assets/Workspace/collapse.png")))
        };
    }
}
