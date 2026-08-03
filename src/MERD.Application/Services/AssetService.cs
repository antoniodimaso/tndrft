using System.Security.Cryptography;
using MERD.Application.Abstractions;
using MERD.Domain.Assets;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public sealed class AssetService(DocumentSession session, IAssetFileReader files)
{
    public async Task<ProjectAsset> AddFileAsync(string path, CancellationToken cancellationToken = default)
        => CommitPrepared(await PrepareFileAsync(path, cancellationToken).ConfigureAwait(true));

    public async Task<ProjectAsset> PrepareFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var content = await files.ReadAsync(path, cancellationToken).ConfigureAwait(true);
        if (content.Data is null || content.Data.LongLength > DomainRules.MaxAssetBytes)
        {
            throw new InvalidDataException($"The asset exceeds the {DomainRules.MaxAssetBytes}-byte limit.");
        }
        if (string.IsNullOrWhiteSpace(content.FileName)
            || content.FileName.Length > 260
            || Path.GetFileName(content.FileName) != content.FileName
            || string.IsNullOrWhiteSpace(content.MediaType)
            || content.MediaType.Length > 255)
        {
            throw new InvalidDataException("The asset has invalid file metadata.");
        }
        var hash = Convert.ToHexString(SHA256.HashData(content.Data));
        var existing = session.Project.Assets.Values.FirstOrDefault(asset => asset.Sha256 == hash);
        if (existing is not null)
        {
            return existing;
        }
        var currentBytes = session.Project.Assets.Values.Aggregate(
            0L,
            static (total, asset) => checked(total + asset.Data.LongLength));
        if (currentBytes > DomainRules.MaxProjectAssetBytes - content.Data.LongLength)
        {
            throw new InvalidDataException(
                $"The project assets would exceed the {DomainRules.MaxProjectAssetBytes}-byte total limit.");
        }

        return new ProjectAsset
        {
            Id = Guid.NewGuid(),
            FileName = content.FileName,
            MediaType = content.MediaType,
            Sha256 = hash,
            Data = content.Data
        };
    }

    public ProjectAsset CommitPrepared(ProjectAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ValidatePrepared(asset);
        if (session.Project.Assets.TryGetValue(asset.Id, out var existingById))
        {
            if (!string.Equals(existingById.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The asset identifier is already used by different content.");
            }
            return existingById;
        }
        var existingByHash = session.Project.Assets.Values.FirstOrDefault(candidate =>
            string.Equals(candidate.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase));
        if (existingByHash is not null)
        {
            return existingByHash;
        }

        var currentBytes = session.Project.Assets.Values.Aggregate(
            0L,
            static (total, candidate) => checked(total + candidate.Data.LongLength));
        if (currentBytes > DomainRules.MaxProjectAssetBytes - asset.Data.LongLength)
        {
            throw new InvalidDataException(
                $"The project assets would exceed the {DomainRules.MaxProjectAssetBytes}-byte total limit.");
        }

        session.Project.Assets.Add(asset.Id, asset);
        session.MarkDirty();
        return asset;
    }

    private static void ValidatePrepared(ProjectAsset asset)
    {
        if (asset.Id == Guid.Empty
            || asset.Data is null
            || asset.Data.LongLength > DomainRules.MaxAssetBytes
            || string.IsNullOrWhiteSpace(asset.FileName)
            || asset.FileName.Length > 260
            || Path.GetFileName(asset.FileName) != asset.FileName
            || string.IsNullOrWhiteSpace(asset.MediaType)
            || asset.MediaType.Length > 255)
        {
            throw new InvalidDataException("The prepared asset is invalid.");
        }

        var hash = Convert.ToHexString(SHA256.HashData(asset.Data));
        if (!string.Equals(hash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The prepared asset checksum is invalid.");
        }
    }
}
