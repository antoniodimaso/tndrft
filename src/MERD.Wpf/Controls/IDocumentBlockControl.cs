using MERD.Domain.Blocks;

namespace MERD.Wpf.Controls;

public interface IDocumentBlockControl
{
    Guid BlockId { get; }
    event EventHandler? Changed;
    event EventHandler? DeleteRequested;
    DocumentBlock ToDomainBlock();
}
