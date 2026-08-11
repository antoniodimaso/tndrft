using System.Security.Cryptography;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain.Assets;
using MERD.Domain.Validation;

namespace MERD.Application.Services;

public sealed class AssetService(
    DocumentSession session,
    IAssetFileReader files,
    IApplicationDispatcher? dispatcher = null)
{
    private readonly IApplicationDispatcher _dispatcher = dispatcher ?? InlineApplicationDispatcher.Instance;

    public async Task<ProjectAsset> AddFileAsync(string path, CancellationToken cancellationToken = default)
    {
        var prepared = await PrepareFileAsync(path, cancellationToken).ConfigureAwait(false);
        return await _dispatcher.InvokeAsync(
            () => CommitPrepared(prepared),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProjectAsset> PrepareFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var content = await files.ReadAsync(path, cancellationToken).ConfigureAwait(false);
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
        var inventory = await _dispatcher.InvokeAsync(() =>
        {
            var existing = session.Snapshot.Assets.Values.FirstOrDefault(asset => asset.Sha256 == hash);
            var currentBytes = session.Snapshot.Assets.Values.Aggregate(
                0L,
                static (total, asset) => checked(total + asset.Data.Length));
            return (Existing: existing, CurrentBytes: currentBytes);
        }, cancellationToken).ConfigureAwait(false);
        if (inventory.Existing is not null)
        {
            return inventory.Existing;
        }
        if (inventory.CurrentBytes > DomainRules.MaxProjectAssetBytes - content.Data.LongLength)
        {
            throw new InvalidDataException(
                $"The project assets would exceed the {DomainRules.MaxProjectAssetBytes}-byte total limit.");
        }

        return ProjectAsset.Create(content.FileName, content.MediaType, content.Data);
    }

    public ProjectAsset CommitPrepared(ProjectAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ValidatePrepared(asset);
        if (session.Snapshot.Assets.TryGetValue(asset.Id, out var existingById))
        {
            if (!string.Equals(existingById.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The asset identifier is already used by different content.");
            }
            return existingById;
        }
        var existingByHash = session.Snapshot.Assets.Values.FirstOrDefault(candidate =>
            string.Equals(candidate.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase));
        if (existingByHash is not null)
        {
            return existingByHash;
        }

        var currentBytes = session.Snapshot.Assets.Values.Aggregate(
            0L,
            static (total, candidate) => checked(total + candidate.Data.Length));
        if (currentBytes > DomainRules.MaxProjectAssetBytes - asset.Data.Length)
        {
            throw new InvalidDataException(
                $"The project assets would exceed the {DomainRules.MaxProjectAssetBytes}-byte total limit.");
        }

        var result = session.Execute(new AddAssetCommand(asset));
        if (!result.Succeeded || result.Value is null)
        {
            throw new InvalidDataException(result.Error ?? "The asset could not be committed.");
        }
        return result.Value;
    }

    private static void ValidatePrepared(ProjectAsset asset)
    {
        if (asset.Id == Guid.Empty
            || asset.Data.Length > DomainRules.MaxAssetBytes
            || string.IsNullOrWhiteSpace(asset.FileName)
            || asset.FileName.Length > 260
            || Path.GetFileName(asset.FileName) != asset.FileName
            || string.IsNullOrWhiteSpace(asset.MediaType)
            || asset.MediaType.Length > 255)
        {
            throw new InvalidDataException("The prepared asset is invalid.");
        }

        var hash = Convert.ToHexString(SHA256.HashData(asset.Data.Span));
        if (!string.Equals(hash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The prepared asset checksum is invalid.");
        }
    }

    private sealed class AddAssetCommand(ProjectAsset asset) : IDocumentCommand<ProjectAsset>
    {
        public DocumentChangeSet Changes => DocumentChangeSet.ForAsset(asset.Id);

        public DocumentCommandResult<ProjectAsset> Execute(MERD.Domain.MerdProject project)
        {
            if (project.Assets.TryGetValue(asset.Id, out var existing))
            {
                return string.Equals(existing.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase)
                    ? DocumentCommandResult<ProjectAsset>.Success(project, existing)
                    : DocumentCommandResult<ProjectAsset>.Failure(project, "The asset identifier is already used by different content.");
            }
            return DocumentCommandResult<ProjectAsset>.Success(
                project with { Assets = project.Assets.Add(asset.Id, asset) }, asset);
        }
    }
}
