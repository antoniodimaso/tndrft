using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Presentation.Abstractions;

public interface IPageEditorGateway
{
    bool IsAttached { get; }
    event EventHandler? ContentChanged;
    event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;

    void ShowPage(PageContent page, MerdProject project);
    void Clear();
    void Flush();
    void Focus();
    void InsertImage(ImageBlock image);
    void InsertMath(MathBlock math);
    void InsertDrawing(DrawingBlock drawing);
    void SetZoom(double zoomFactor);
}

public sealed record EditorStatusChangedEventArgs(int WordCount, int CharacterCount, double ZoomFactor);
