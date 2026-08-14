using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Application.Services;
using MERD.Application.Results;
using MERD.Domain.Assets;
using MERD.Domain.Documents;
using MERD.Editor.Contracts;
using MERD.Extensibility.Contracts;

namespace MERD.Avalonia.Editor;

/// <summary>Owns page, snapshot and asset transfers while preserving generation cancellation.</summary>
internal sealed class EditorTransferCoordinator(
    EditorPageSession pageSession,
    EditorWebViewLifecycle lifecycle,
    TiptapDocumentMapper mapper,
    Func<EditorEnvelope, int?, CancellationToken, Task> sendCore,
    Action<Task, string> track,
    Func<Task> flushPending,
    Func<EditorPendingInsertion?> takeDeferredInsertion,
    Func<PageContent?> currentPage,
    Func<DocumentSnapshot?> currentSnapshot)
{
    private const int TransferChunkCharacters = EditorProtocol.TransferChunkCharacters;
    private const int MaxTransferCharacters = EditorProtocol.MaxDocumentTransferCharacters;
    private const int MaxEditorAssetBytes = EditorProtocol.MaxAssetBytes;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public void StartPageLoad(PageContent page, DocumentSnapshot snapshot, int generation)
    {
        pageSession.CancelTransfer();
        pageSession.IsDocumentReady = false;
        var cancellation = new CancellationTokenSource();
        pageSession.TransferCancellation = cancellation;
        track(SendPageLoadAndFlushAsync(page, snapshot, generation, cancellation.Token), EditorMessageTypes.LoadDocument);
    }

    public async Task TransferAssetAsync(
        Guid assetId,
        IAssetContent content,
        string mediaType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        if (assetId == Guid.Empty) throw new ArgumentException("The asset identifier is invalid.", nameof(assetId));
        if (content.Length > MaxEditorAssetBytes)
        {
            throw new InvalidDataException("The editor asset exceeds the transfer limit.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            pageSession.TransferCancellation?.Token ?? CancellationToken.None);
        var token = linked.Token;
        var generation = pageSession.Generation;
        var transferId = Guid.NewGuid().ToString("N");
        await BeginAssetTransferAsync(
            transferId,
            assetId.ToString("D"),
            $"data:{mediaType};base64",
            generation,
            token).ConfigureAwait(true);

        await using var stream = await content.OpenReadAsync(token).ConfigureAwait(true);
        var buffer = new byte[192 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(true);
            if (read == 0) break;
            await AppendAssetChunkAsync(
                transferId,
                Convert.ToBase64String(buffer, 0, read),
                generation,
                token).ConfigureAwait(true);
        }
        await CommitAssetTransferAsync(transferId, generation, token).ConfigureAwait(true);
    }

    public async Task SendInsertionAsync(EditorPendingInsertion insertion)
    {
        if (insertion.Generation != pageSession.Generation) return;

        if (insertion.Assets is not null)
        {
            foreach (var (assetId, sourceNode) in insertion.Assets)
            {
                if (sourceNode is JsonObject assetReference
                    && Guid.TryParse(assetReference["projectAssetId"]?.GetValue<string>(), out var projectAssetId)
                    && currentSnapshot()?.FindAsset(projectAssetId) is { } projectAsset)
                {
                    await SendAssetBytesAsync(
                        projectAsset,
                        insertion.Generation,
                        pageSession.TransferCancellation?.Token ?? CancellationToken.None).ConfigureAwait(true);
                    continue;
                }
                if (sourceNode is not JsonValue sourceValue || !sourceValue.TryGetValue<string>(out var source)) continue;

                var separator = source.IndexOf(',');
                var prefix = separator >= 0 ? source[..(separator + 1)] : string.Empty;
                var content = separator >= 0 ? source[(separator + 1)..] : source;
                var transferId = Guid.NewGuid().ToString("N");
                var token = pageSession.TransferCancellation?.Token ?? CancellationToken.None;
                await BeginAssetTransferAsync(transferId, assetId, prefix, insertion.Generation, token).ConfigureAwait(true);
                foreach (var chunk in Chunk(content))
                {
                    await AppendAssetChunkAsync(transferId, chunk, insertion.Generation, token).ConfigureAwait(true);
                }
                await CommitAssetTransferAsync(transferId, insertion.Generation, token).ConfigureAwait(true);
            }
        }

        await sendCore(new EditorEnvelope(
            EditorMessageTypes.InsertContent,
            new JsonObject
            {
                ["node"] = insertion.Node.DeepClone(),
                ["placement"] = insertion.Placement == MerdEditorInsertionPlacement.TopLevelAfterSelection
                    ? "topLevelAfterSelection"
                    : "selection"
            }),
            insertion.Generation,
            CancellationToken.None).ConfigureAwait(true);
    }

    public async Task InitializeReadyEditorAsync()
    {
        await flushPending().ConfigureAwait(true);
        var generation = pageSession.Generation;
        if (currentPage() is { } page && currentSnapshot() is { } snapshot)
        {
            pageSession.CancelTransfer();
            pageSession.IsDocumentReady = false;
            var cancellation = new CancellationTokenSource();
            pageSession.TransferCancellation = cancellation;
            await SendPageLoadAndFlushAsync(page, snapshot, generation, cancellation.Token).ConfigureAwait(true);
        }

        while (lifecycle.IsReady && takeDeferredInsertion() is { } insertion)
        {
            await SendInsertionAsync(insertion).ConfigureAwait(true);
        }
    }

    private async Task SendPageLoadAndFlushAsync(
        PageContent page,
        DocumentSnapshot snapshot,
        int generation,
        CancellationToken cancellationToken)
    {
        await SendPageLoadAsync(page, snapshot, generation, cancellationToken).ConfigureAwait(true);
        if (generation != pageSession.Generation || cancellationToken.IsCancellationRequested) return;

        pageSession.IsDocumentReady = true;
        await flushPending().ConfigureAwait(true);
    }

    private async Task SendPageLoadAsync(
        PageContent page,
        DocumentSnapshot snapshot,
        int generation,
        CancellationToken cancellationToken)
    {
        var transferId = Guid.NewGuid().ToString("N");
        await sendCore(new EditorEnvelope(
            EditorMessageTypes.BeginDocumentTransfer,
            new JsonObject
            {
                ["transferId"] = transferId,
                ["pageId"] = page.Id.ToString("D")
            }), generation, cancellationToken).ConfigureAwait(true);

        foreach (var assetId in DocumentAssetReferences.Collect(page).OrderBy(id => id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (snapshot.Assets.TryGetValue(assetId, out var asset))
            {
                await SendAssetBytesAsync(asset, generation, cancellationToken).ConfigureAwait(true);
            }
        }

        var loadPayload = mapper.CreateLoadPayload(page);
        loadPayload["generation"] = generation;
        var documentJson = JsonSerializer.Serialize(loadPayload, JsonOptions);
        if (documentJson.Length > MaxTransferCharacters)
        {
            throw new InvalidDataException("The selected page exceeds the editor-transfer limit.");
        }

        foreach (var chunk in Chunk(documentJson))
        {
            await sendCore(new EditorEnvelope(
                EditorMessageTypes.AppendDocumentChunk,
                new JsonObject
                {
                    ["transferId"] = transferId,
                    ["chunk"] = chunk
                }), generation, cancellationToken).ConfigureAwait(true);
        }

        await sendCore(new EditorEnvelope(
            EditorMessageTypes.CommitDocumentTransfer,
            new JsonObject { ["transferId"] = transferId }), generation, cancellationToken).ConfigureAwait(true);
    }

    private async Task SendAssetBytesAsync(ProjectAsset asset, int generation, CancellationToken cancellationToken)
    {
        if (asset.Length > MaxEditorAssetBytes)
        {
            throw new InvalidDataException(
                $"Asset '{asset.FileName}' exceeds the {MaxEditorAssetBytes / (1024 * 1024)} MiB editor-transfer limit.");
        }

        var transferId = Guid.NewGuid().ToString("N");
        await BeginAssetTransferAsync(
            transferId,
            asset.Id.ToString("D"),
            $"data:{asset.MediaType};base64,",
            generation,
            cancellationToken).ConfigureAwait(true);
        await using var stream = await asset.Content.OpenReadAsync(cancellationToken).ConfigureAwait(true);
        var buffer = new byte[192 * 1024];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(true);
            if (count == 0) break;
            await AppendAssetChunkAsync(
                transferId,
                Convert.ToBase64String(buffer, 0, count),
                generation,
                cancellationToken).ConfigureAwait(true);
        }
        await CommitAssetTransferAsync(transferId, generation, cancellationToken).ConfigureAwait(true);
    }

    private Task BeginAssetTransferAsync(string transferId, string assetId, string prefix, int generation, CancellationToken cancellationToken)
        => sendCore(new EditorEnvelope(
            EditorMessageTypes.BeginAssetTransfer,
            new JsonObject { ["transferId"] = transferId, ["assetId"] = assetId, ["prefix"] = prefix }),
            generation, cancellationToken);

    private Task AppendAssetChunkAsync(string transferId, string chunk, int generation, CancellationToken cancellationToken)
        => sendCore(new EditorEnvelope(
            EditorMessageTypes.AppendAssetChunk,
            new JsonObject { ["transferId"] = transferId, ["chunk"] = chunk }),
            generation, cancellationToken);

    private Task CommitAssetTransferAsync(string transferId, int generation, CancellationToken cancellationToken)
        => sendCore(new EditorEnvelope(
            EditorMessageTypes.CommitAssetTransfer,
            new JsonObject { ["transferId"] = transferId }),
            generation, cancellationToken);

    private static IEnumerable<string> Chunk(string value)
    {
        for (var offset = 0; offset < value.Length; offset += TransferChunkCharacters)
        {
            yield return value.Substring(offset, Math.Min(TransferChunkCharacters, value.Length - offset));
        }
    }
}
