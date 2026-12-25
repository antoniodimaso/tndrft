using System.Text.Json.Nodes;
using tndrft.Application.Results;
using tndrft.Domain.Assets;
using tndrft.Domain.Documents;
using tndrft.Editor.Contracts;
using tndrft.Extensibility.Contracts;
using tndrft.Kernel;

namespace tndrft.Avalonia.Editor;

internal sealed class EditorTransferCoordinator(
    EditorPageSession pageSession,
    EditorWebViewLifecycle lifecycle,
    TiptapDocumentMapper mapper,
    Func<EditorEnvelope, int?, CancellationToken, Task> sendCore,
    Action<Task, string> track,
    Func<Task> flushPending,
    Func<EditorPendingInsertion?> takeDeferredInsertion,
    Func<PageContent?> currentPage,
    Func<DocumentSnapshot?> currentSnapshot,
    Action<int> markPageClean)
{
    private readonly EditorPageTransferWriter _writer = new(mapper, sendCore);

    public void InvalidateRuntimeCaches() => _writer.InvalidateRuntimeCaches();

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
        if (content.Length > EditorProtocol.MaxAssetBytes)
        {
            throw new InvalidDataException("The editor asset exceeds the transfer limit.");
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            pageSession.TransferCancellation?.Token ?? CancellationToken.None);
        var token = linked.Token;
        var generation = pageSession.Generation;
        var transferId = Guid.NewGuid().ToString("N");
        await _writer.BeginAssetTransferAsync(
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
            await _writer.AppendAssetChunkAsync(
                transferId,
                Convert.ToBase64String(buffer, 0, read),
                generation,
                token).ConfigureAwait(true);
        }
        await _writer.CommitAssetTransferAsync(transferId, generation, token).ConfigureAwait(true);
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
                    await _writer.SendProjectAssetIfNeededAsync(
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
                await _writer.BeginAssetTransferAsync(transferId, assetId, prefix, insertion.Generation, token).ConfigureAwait(true);
                foreach (var chunk in EditorPageTransferWriter.Chunk(content))
                {
                    await _writer.AppendAssetChunkAsync(transferId, chunk, insertion.Generation, token).ConfigureAwait(true);
                }
                await _writer.CommitAssetTransferAsync(transferId, insertion.Generation, token).ConfigureAwait(true);
            }
        }

        await sendCore(new EditorEnvelope(
            EditorMessageTypes.InsertContent,
            new JsonObject
            {
                ["node"] = insertion.Node.DeepClone(),
                ["placement"] = insertion.Placement == EditorInsertionPlacement.TopLevelAfterSelection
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
        await _writer.SendPageAsync(page, snapshot.Assets, generation, cancellationToken).ConfigureAwait(true);
        if (generation != pageSession.Generation || cancellationToken.IsCancellationRequested) return;

        pageSession.IsDocumentReady = true;
        await flushPending().ConfigureAwait(true);
        if (generation == pageSession.Generation && !cancellationToken.IsCancellationRequested)
        {
            markPageClean(generation);
        }
    }

}
