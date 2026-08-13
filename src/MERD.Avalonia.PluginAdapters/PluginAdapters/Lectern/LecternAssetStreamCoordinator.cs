using System.Text.Json;
using MERD.Domain.Assets;

namespace MERD.Avalonia.PluginAdapters.Lectern;

/// <summary>Streams a prepared PDF asset to the Lectern JavaScript viewer.</summary>
internal sealed class LecternAssetStreamCoordinator(Func<string, CancellationToken, Task> invokeScript)
{
    private const int TransferChunkBytes = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task TransferAsync(ProjectAsset asset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);
        await using var assetStream = await asset.Content.OpenReadAsync(cancellationToken);
        var buffer = new byte[TransferChunkBytes];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = await assetStream.ReadAsync(buffer, cancellationToken);
            if (count == 0) break;
            var base64 = Convert.ToBase64String(buffer, 0, count);
            var encoded = JsonSerializer.Serialize(base64, JsonOptions);
            await invokeScript($"window.lecternHost.appendChunk({encoded});", cancellationToken);
        }
    }
}
