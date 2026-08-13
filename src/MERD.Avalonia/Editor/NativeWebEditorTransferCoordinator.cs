
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Avalonia.Services;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Editor.Contracts;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Avalonia.Editor;

public sealed partial class NativeWebEditorGateway
{
    private void StartPageLoad(PageContent page, DocumentSnapshot snapshot, int generation)
    {
        CancelPageLoad();
        var cancellation = new CancellationTokenSource();
        _pageLoadCancellation = cancellation;
        Track(SendPageLoadAsync(page, snapshot, generation, cancellation.Token), EditorMessageTypes.LoadDocument);
    }

    private async Task SendPageLoadAsync(
        PageContent page,
        DocumentSnapshot snapshot,
        int generation,
        CancellationToken cancellationToken)
    {
        var transferId = Guid.NewGuid().ToString("N");

        await SendCoreAsync(new EditorEnvelope(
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

        var loadPayload = _mapper.CreateLoadPayload(page);
        loadPayload["generation"] = generation;
        var documentJson = JsonSerializer.Serialize(loadPayload, JsonOptions);
        if (documentJson.Length > MaxTransferCharacters)
        {
            throw new InvalidDataException("The selected page exceeds the editor-transfer limit.");
        }
        foreach (var chunk in Chunk(documentJson))
        {
            await SendCoreAsync(new EditorEnvelope(
                EditorMessageTypes.AppendDocumentChunk,
                new JsonObject
                {
                    ["transferId"] = transferId,
                    ["chunk"] = chunk
                }), generation, cancellationToken).ConfigureAwait(true);
        }
        await SendCoreAsync(new EditorEnvelope(
            EditorMessageTypes.CommitDocumentTransfer,
            new JsonObject { ["transferId"] = transferId }), generation, cancellationToken).ConfigureAwait(true);
    }

    private async Task SendAssetBytesAsync(
        MERD.Domain.Assets.ProjectAsset asset,
        int generation,
        CancellationToken cancellationToken)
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

    private async Task SendInsertionAsync(EditorPendingInsertion insertion)
    {
        if (insertion.Generation != _generation)
        {
            return;
        }
        if (insertion.Assets is not null)
        {
            foreach (var (assetId, sourceNode) in insertion.Assets)
            {
                if (sourceNode is JsonObject assetReference
                    && Guid.TryParse(assetReference["projectAssetId"]?.GetValue<string>(), out var projectAssetId)
                    && _currentSnapshot?.FindAsset(projectAssetId) is { } projectAsset)
                {
                    await SendAssetBytesAsync(
                        projectAsset,
                        insertion.Generation,
                        _pageLoadCancellation?.Token ?? CancellationToken.None).ConfigureAwait(true);
                    continue;
                }
                if (sourceNode is not JsonValue sourceValue || !sourceValue.TryGetValue<string>(out var source))
                {
                    continue;
                }
                var separator = source.IndexOf(',');
                var prefix = separator >= 0 ? source[..(separator + 1)] : string.Empty;
                var content = separator >= 0 ? source[(separator + 1)..] : source;
                var transferId = Guid.NewGuid().ToString("N");
                await BeginAssetTransferAsync(
                    transferId,
                    assetId,
                    prefix,
                    insertion.Generation,
                    _pageLoadCancellation?.Token ?? CancellationToken.None).ConfigureAwait(true);
                foreach (var chunk in Chunk(content))
                {
                    await AppendAssetChunkAsync(
                        transferId,
                        chunk,
                        insertion.Generation,
                        _pageLoadCancellation?.Token ?? CancellationToken.None).ConfigureAwait(true);
                }
                await CommitAssetTransferAsync(
                    transferId,
                    insertion.Generation,
                        _pageLoadCancellation?.Token ?? CancellationToken.None).ConfigureAwait(true);
            }
        }

        await SendCoreAsync(new EditorEnvelope(
            EditorMessageTypes.InsertContent,
            new JsonObject
            {
                ["node"] = insertion.Node.DeepClone(),
                ["placement"] = insertion.Placement == MerdEditorInsertionPlacement.TopLevelAfterSelection
                    ? "topLevelAfterSelection"
                    : "selection"
            }), insertion.Generation).ConfigureAwait(true);
    }

    private Task BeginAssetTransferAsync(
        string transferId,
        string assetId,
        string prefix,
        int generation,
        CancellationToken cancellationToken)
        => SendCoreAsync(new EditorEnvelope(
            EditorMessageTypes.BeginAssetTransfer,
            new JsonObject
            {
                ["transferId"] = transferId,
                ["assetId"] = assetId,
                ["prefix"] = prefix
            }), generation, cancellationToken);

    private Task AppendAssetChunkAsync(
        string transferId,
        string chunk,
        int generation,
        CancellationToken cancellationToken)
        => SendCoreAsync(new EditorEnvelope(
            EditorMessageTypes.AppendAssetChunk,
            new JsonObject
            {
                ["transferId"] = transferId,
                ["chunk"] = chunk
            }), generation, cancellationToken);

    private Task CommitAssetTransferAsync(
        string transferId,
        int generation,
        CancellationToken cancellationToken)
        => SendCoreAsync(new EditorEnvelope(
            EditorMessageTypes.CommitAssetTransfer,
            new JsonObject { ["transferId"] = transferId }), generation, cancellationToken);

    private async Task InitializeReadyEditorAsync()
    {
        await FlushPendingAsync().ConfigureAwait(true);
        var generation = _generation;
        if (_currentPage is not null && _currentSnapshot is not null)
        {
            CancelPageLoad();
            var cancellation = new CancellationTokenSource();
            _pageLoadCancellation = cancellation;
            await SendPageLoadAsync(
                _currentPage,
                _currentSnapshot,
                generation,
                cancellation.Token).ConfigureAwait(true);
        }

        while (_ready && _deferredInsertions.TryDequeue(out var insertion))
        {
            await SendInsertionAsync(insertion).ConfigureAwait(true);
        }
    }

    private static IEnumerable<string> Chunk(string value)
    {
        for (var offset = 0; offset < value.Length; offset += TransferChunkCharacters)
        {
            yield return value.Substring(offset, Math.Min(TransferChunkCharacters, value.Length - offset));
        }
    }

}
