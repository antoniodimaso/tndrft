using MERD.Domain.Assets;
using MERD.Editor.Contracts;

namespace MERD.Presentation.Abstractions;

public sealed record EditorAcknowledgement(
    string MessageId,
    bool Accepted,
    string? Error = null);

/// <summary>Transport boundary for typed editor messages and acknowledgements.</summary>
public interface IEditorTransport
{
    ValueTask<EditorAcknowledgement> SendAsync(
        EditorEnvelope message,
        CancellationToken cancellationToken = default);
}

/// <summary>Streaming transfer boundary for large editor assets.</summary>
public interface IEditorTransferManager
{
    Task TransferAssetAsync(
        Guid assetId,
        IAssetContent content,
        string mediaType,
        CancellationToken cancellationToken = default);
}
