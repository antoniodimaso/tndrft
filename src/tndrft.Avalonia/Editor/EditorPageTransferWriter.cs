using System.Text.Json;
using System.Text.Json.Nodes;
using tndrft.Domain.Assets;
using tndrft.Domain.Documents;
using tndrft.Editor.Contracts;
using tndrft.Kernel;

namespace tndrft.Avalonia.Editor;

internal sealed class EditorPageTransferWriter(
    TiptapDocumentMapper mapper,
    Func<EditorEnvelope, int?, CancellationToken, Task> sendCore)
{
    private const int TransferChunkCharacters = EditorProtocol.TransferChunkCharacters;
    private const int MaxTransferCharacters = EditorProtocol.MaxDocumentTransferCharacters;
    private const int MaxEditorAssetBytes = EditorProtocol.MaxAssetBytes;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };
    private readonly PagePayloadCache _pagePayloadCache = new(8);
    private readonly HashSet<(Guid AssetId, ContentHash Hash)> _transferredAssets = [];

    public void InvalidateRuntimeCaches()
    {
        _pagePayloadCache.Clear();
        _transferredAssets.Clear();
    }

    public async Task SendPageAsync(
        PageContent page,
        IReadOnlyDictionary<Guid, ProjectAsset> assets,
        int generation,
        CancellationToken cancellationToken)
    {
        var transferId = Guid.NewGuid().ToString("N");
        var pageAssets = DocumentAssetReferences.Collect(page).Order()
            .Select(id => assets.TryGetValue(id, out var asset)
                ? asset
                : throw new InvalidDataException($"The page references an unavailable asset '{id}'.")).ToArray();
        var pageAssetKeys = pageAssets.Select(asset => (asset.Id, asset.Hash)).ToHashSet();
        _transferredAssets.IntersectWith(pageAssetKeys);
        await sendCore(new EditorEnvelope(
            EditorMessageTypes.BeginDocumentTransfer,
            new JsonObject
            {
                ["transferId"] = transferId,
                ["pageId"] = page.Id.ToString("D"),
                ["retainedAssetIds"] = new JsonArray(_transferredAssets
                    .Select(key => (JsonNode?)JsonValue.Create(key.AssetId.ToString("D"))).ToArray())
            }), generation, cancellationToken).ConfigureAwait(true);

        foreach (var asset in pageAssets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SendProjectAssetIfNeededAsync(asset, generation, cancellationToken).ConfigureAwait(true);
        }

        var documentJson = _pagePayloadCache.GetSerializedPayload(
            page,
            mapper.MappingVersion,
            generation,
            () =>
            {
                var loadPayload = mapper.CreateLoadPayload(page);
                loadPayload["generation"] = 0;
                return JsonSerializer.Serialize(loadPayload, JsonOptions);
            });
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

    public async Task SendProjectAssetIfNeededAsync(
        ProjectAsset asset,
        int generation,
        CancellationToken cancellationToken)
    {
        if (!_transferredAssets.Add((asset.Id, asset.Hash))) return;
        try
        {
            await SendAssetBytesAsync(asset, generation, cancellationToken).ConfigureAwait(true);
        }
        catch
        {
            _transferredAssets.Remove((asset.Id, asset.Hash));
            throw;
        }
    }

    public Task BeginAssetTransferAsync(string transferId, string assetId, string prefix, int generation, CancellationToken cancellationToken)
        => sendCore(new EditorEnvelope(
            EditorMessageTypes.BeginAssetTransfer,
            new JsonObject { ["transferId"] = transferId, ["assetId"] = assetId, ["prefix"] = prefix }),
            generation, cancellationToken);

    public Task AppendAssetChunkAsync(string transferId, string chunk, int generation, CancellationToken cancellationToken)
        => sendCore(new EditorEnvelope(
            EditorMessageTypes.AppendAssetChunk,
            new JsonObject { ["transferId"] = transferId, ["chunk"] = chunk }),
            generation, cancellationToken);

    public Task CommitAssetTransferAsync(string transferId, int generation, CancellationToken cancellationToken)
        => sendCore(new EditorEnvelope(
            EditorMessageTypes.CommitAssetTransfer,
            new JsonObject { ["transferId"] = transferId }),
            generation, cancellationToken);

    public static IEnumerable<string> Chunk(string value)
    {
        for (var offset = 0; offset < value.Length; offset += TransferChunkCharacters)
        {
            yield return value.Substring(offset, Math.Min(TransferChunkCharacters, value.Length - offset));
        }
    }

    private sealed class PagePayloadCache(int capacity)
    {
        private readonly int _capacity = capacity > 0
            ? capacity
            : throw new ArgumentOutOfRangeException(nameof(capacity));
        private readonly Dictionary<Guid, Entry> _entries = [];
        private readonly LinkedList<Guid> _order = [];

        public string GetSerializedPayload(
            PageContent page,
            long mappingVersion,
            int generation,
            Func<string> factory)
        {
            if (!_entries.TryGetValue(page.Id, out var entry)
                || !ReferenceEquals(entry.Page, page)
                || entry.MappingVersion != mappingVersion)
            {
                var serialized = factory();
                var marker = "\"generation\":0";
                var markerIndex = serialized.LastIndexOf(marker, StringComparison.Ordinal);
                if (markerIndex < 0)
                    throw new InvalidDataException("The editor payload has no generation marker.");
                entry = new Entry(
                    page,
                    mappingVersion,
                    serialized[..markerIndex],
                    serialized[(markerIndex + marker.Length)..]);
                _entries[page.Id] = entry;
            }

            _order.Remove(page.Id);
            _order.AddFirst(page.Id);
            while (_order.Count > _capacity)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _entries.Remove(last.Value);
            }

            return $"{entry.Prefix}\"generation\":{generation}{entry.Suffix}";
        }

        public void Clear()
        {
            _entries.Clear();
            _order.Clear();
        }

        private sealed record Entry(
            PageContent Page,
            long MappingVersion,
            string Prefix,
            string Suffix);
    }
}
