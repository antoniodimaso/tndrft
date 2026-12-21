using tndrft.Application.Results;
using tndrft.Domain.Documents;

namespace tndrft.Avalonia.Editor;


internal sealed class EditorPageSession : IDisposable
{
    public int Generation { get; set; }
    public bool IsDocumentReady { get; set; }
    public bool IsReady { get; set; }
    public bool IsTrustedNavigation { get; set; }
    public PageContent? Page { get; set; }
    public DocumentSnapshot? Snapshot { get; set; }
    public CancellationTokenSource? TransferCancellation { get; set; }

    public void CancelTransfer()
    {
        TransferCancellation?.Cancel();
        TransferCancellation?.Dispose();
        TransferCancellation = null;
    }

    public void Dispose() => CancelTransfer();
}
