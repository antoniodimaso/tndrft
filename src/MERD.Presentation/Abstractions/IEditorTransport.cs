using MERD.Domain.Assets;
using MERD.Editor.Contracts;

namespace MERD.Presentation.Abstractions;

public sealed record EditorAcknowledgement(
    string MessageId,
    bool Accepted,
    string? Error = null);


public interface IEditorTransport
{
    ValueTask<EditorAcknowledgement> SendAsync(
        EditorEnvelope message,
        CancellationToken cancellationToken = default);
}


public interface IEditorTransferManager
{
    Task TransferAssetAsync(
        Guid assetId,
        IAssetContent content,
        string mediaType,
        CancellationToken cancellationToken = default);
}
