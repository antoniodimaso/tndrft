using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Presentation.Abstractions;
using MERD.Wpf.Controls;

namespace MERD.Wpf.Services;

public sealed class PageEditorGateway : IPageEditorGateway
{
    private RichDocumentEditor? _editor;

    public bool IsAttached => _editor is not null;
    public event EventHandler? ContentChanged;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;

    public void Attach(RichDocumentEditor editor)
    {
        if (_editor is not null)
        {
            _editor.ContentChanged -= OnContentChanged;
            _editor.StatusChanged -= OnStatusChanged;
        }

        _editor = editor;
        _editor.ContentChanged += OnContentChanged;
        _editor.StatusChanged += OnStatusChanged;
    }

    public void ShowPage(PageContent page, MerdProject project) => _editor?.LoadPage(page, project);
    public void Clear() => _editor?.ClearPage();
    public void Flush() => _editor?.Flush();
    public void Focus() => _editor?.FocusEditor();
    public void InsertImage(ImageBlock image) => _editor?.InsertImage(image);
    public void InsertMath(MathBlock math) => _editor?.InsertMath(math);
    public void InsertDrawing(DrawingBlock drawing) => _editor?.InsertDrawing(drawing);
    public void SetZoom(double zoomFactor) => _editor?.SetZoom(zoomFactor);

    private void OnContentChanged(object? sender, EventArgs eventArgs) => ContentChanged?.Invoke(this, EventArgs.Empty);
    private void OnStatusChanged(object? sender, EditorStatusChangedEventArgs eventArgs) => StatusChanged?.Invoke(this, eventArgs);
}
