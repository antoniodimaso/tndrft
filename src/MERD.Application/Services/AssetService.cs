using System.Security.Cryptography;
using MERD.Domain.Assets;

namespace MERD.Application.Services;

public sealed class AssetService(DocumentSession session)
{
    public async Task<ProjectAsset> AddFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("File asset non trovato.", path);
        }
        if (info.Length > 100L * 1024L * 1024L)
        {
            throw new InvalidDataException("L’asset supera il limite di 100 MiB.");
        }

        var data = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var hash = Convert.ToHexString(SHA256.HashData(data));
        var existing = session.Project.Assets.Values.FirstOrDefault(asset => asset.Sha256 == hash);
        if (existing is not null)
        {
            return existing;
        }

        var asset = new ProjectAsset
        {
            Id = Guid.NewGuid(),
            FileName = Path.GetFileName(path),
            MediaType = GetMediaType(path),
            Sha256 = hash,
            Data = data
        };

        session.Project.Assets.Add(asset.Id, asset);
        session.MarkDirty();
        return asset;
    }

    private static string GetMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        _ => "application/octet-stream"
    };
}
