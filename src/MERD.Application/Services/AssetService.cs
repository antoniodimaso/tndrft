using System.Security.Cryptography;
using MERD.Application.Abstractions;
using MERD.Domain.Assets;

namespace MERD.Application.Services;

public sealed class AssetService(DocumentSession session, IAssetFileReader files)
{
    public async Task<ProjectAsset> AddFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var content = await files.ReadAsync(path, cancellationToken).ConfigureAwait(true);
        var hash = Convert.ToHexString(SHA256.HashData(content.Data));
        var existing = session.Project.Assets.Values.FirstOrDefault(asset => asset.Sha256 == hash);
        if (existing is not null)
        {
            return existing;
        }

        var asset = new ProjectAsset
        {
            Id = Guid.NewGuid(),
            FileName = content.FileName,
            MediaType = content.MediaType,
            Sha256 = hash,
            Data = content.Data
        };

        session.Project.Assets.Add(asset.Id, asset);
        session.MarkDirty();
        return asset;
    }
}
