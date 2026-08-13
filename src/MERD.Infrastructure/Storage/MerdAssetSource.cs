using System.Collections.Immutable;
using System.IO.Compression;
using MERD.Domain;
using MERD.Domain.Assets;

namespace MERD.Infrastructure.Storage;

internal sealed class MerdAssetSource(IZipRevisionStore revisions)
{
    public ImmutableDictionary<Guid, ProjectAsset> CreateLazyAssets(
        string packagePath,
        ZipRevisionIndex index,
        MerdManifest manifest,
        Action<MerdAssetEntry, HashSet<Guid>, Dictionary<string, MerdAssetEntry>> validate)
    {
        var assets = ImmutableDictionary.CreateBuilder<Guid, ProjectAsset>();
        var assetIds = new HashSet<Guid>();
        var assetEntries = new Dictionary<string, MerdAssetEntry>(StringComparer.Ordinal);
        foreach (var entry in manifest.Assets)
        {
            validate(entry, assetIds, assetEntries);
            var content = new ZipAssetContent(
                packagePath,
                index,
                entry.Entry,
                entry.Length,
                new ContentHash(entry.Sha256),
                revisions);
            assets.Add(entry.Id, ProjectAsset.FromContent(
                entry.Id, entry.FileName, entry.MediaType, content));
        }
        return assets.ToImmutable();
    }

    public async Task<IReadOnlySet<string>> ListStoredEntriesAsync(
        string storagePath,
        ZipRevisionIndex? parentIndex,
        CancellationToken cancellationToken)
        => parentIndex is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : await revisions.ListEntriesAsync(storagePath, parentIndex, cancellationToken).ConfigureAwait(false);

    public static IEnumerable<ZipRevisionEntrySource> NewBlobEntries(
        MerdProject project,
        MerdManifest manifest,
        IReadOnlySet<string> storedEntries)
    {
        foreach (var entry in manifest.Assets
                     .GroupBy(asset => asset.Sha256, StringComparer.OrdinalIgnoreCase)
                     .Select(group => group.First()))
        {
            if (storedEntries.Contains(entry.Entry)) continue;
            var asset = project.Assets[entry.Id];
            yield return new ZipRevisionEntrySource(
                entry.Entry,
                token => asset.Content.OpenReadAsync(token),
                CompressionLevel.Optimal);
        }
    }
}
