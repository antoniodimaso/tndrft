using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace tndrft.Avalonia.Docking;

internal sealed class ToolbarDragGhost : Control
{
    private readonly RenderTargetBitmap _snapshot;
    private readonly Size _groupSize;
    private Point _position;

    public ToolbarDragGhost(RenderTargetBitmap snapshot, Size groupSize)
    {
        _snapshot = snapshot;
        _groupSize = groupSize;
        IsHitTestVisible = false;
        ClipToBounds = false;
        Classes.Add("toolbar-drag-ghost");
    }

    public void SetPosition(Point position)
    {
        _position = position;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawImage(_snapshot, new Rect(_snapshot.Size), new Rect(_position, _groupSize));
    }
}
