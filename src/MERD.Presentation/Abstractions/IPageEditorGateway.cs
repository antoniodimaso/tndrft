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

public sealed class EditorStatusChangedEventArgs : EventArgs
{
    public EditorStatusChangedEventArgs(int wordCount, int characterCount, double zoomFactor)
    {
        WordCount = wordCount;
        CharacterCount = characterCount;
        ZoomFactor = zoomFactor;
    }

    public int WordCount { get; }
    public int CharacterCount { get; }
    public double ZoomFactor { get; }
}
