using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Extensibility.Documents;
using MERD.Infrastructure.Platform;

namespace MERD.Infrastructure.Storage;

public sealed class MerdPackageRepository : IProjectRepository
{
    private const string ManifestEntryName = "manifest.json";
    private const long MaxPackageBytes = 512L * 1024L * 1024L;
    private const long MaxManifestEntryBytes = 1024L * 1024L;
    private const long MaxDocumentEntryBytes = 128L * 1024L * 1024L;
    private const int MaxEntries = 10_000;
    private readonly JsonSerializerOptions _json = JsonConfiguration.Create(indented: true);
    private readonly IClock _clock;
    private readonly IZipRevisionStore _revisionStore;
    private readonly ZipRevisionStorageOptions _storageOptions;

    public MerdPackageRepository(
        IClock? clock = null,
        IZipRevisionStore? revisionStore = null,
        ZipRevisionStorageOptions? storageOptions = null)
    {
        _clock = clock ?? new SystemClock();
        _revisionStore = revisionStore ?? new MerdZipRevisionStore();
        _storageOptions = storageOptions ?? ZipRevisionStorageOptions.Default;
        if (_storageOptions.MaximumObsoleteRevisions < 0
            || _storageOptions.MaximumUnusedRatio is < 0 or > 1
            || _storageOptions.MinimumUnusedBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(storageOptions), "Invalid ZIP revision storage policy.");
    }

    public async Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("MERD file not found.", path);
        }

        var revisionIndex = await _revisionStore.TryOpenLatestAsync(path, cancellationToken).ConfigureAwait(false);
        if (revisionIndex is not null)
        {
            return await LoadRevisionAsync(path, revisionIndex, cancellationToken).ConfigureAwait(false);
        }

        if (info.Length > MaxPackageBytes)
        {
            throw new InvalidDataException("The MERD file exceeds the maximum allowed size.");
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        ValidateArchive(archive);

        var manifestEntry = archive.GetEntry(ManifestEntryName)
            ?? throw new InvalidDataException("MERD manifest is missing.");
        if (manifestEntry.Length > MaxManifestEntryBytes)
        {
            throw new InvalidDataException("MERD manifest is too large.");
        }
        var manifest = await DeserializeEntryAsync<MerdManifest>(manifestEntry, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Invalid MERD manifest.");

        ValidateManifest(manifest);
        if (manifest.Assets.Any(asset => asset.Length is < 0 or > DomainRules.MaxAssetBytes))
        {
            throw new InvalidDataException("The MERD package declares an invalid asset length.");
        }
        var declaredAssetBytes = manifest.Assets.Aggregate(
            0L,
            (total, asset) => checked(total + asset.Length));
        if (manifest.Assets.Count > DomainRules.MaxAssets
            || declaredAssetBytes > DomainRules.MaxProjectAssetBytes)
        {
            throw new InvalidDataException("The MERD package exceeds the project asset limits.");
        }

        var documentEntry = GetSafeEntry(archive, manifest.DocumentEntry);
        if (documentEntry.Length > MaxDocumentEntryBytes)
        {
            throw new InvalidDataException("MERD document is too large.");
        }
        var documentJson = await DeserializeEntryAsync<JsonObject>(documentEntry, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Invalid MERD document.");
        LegacyContentJsonConverter.Convert(documentJson);
        var persistenceDocument = documentJson.Deserialize<PersistenceProjectV9>(_json)
            ?? throw new InvalidDataException("Invalid MERD document.");
        var document = PersistenceProjectV9Mapper.ToDomain(persistenceDocument);
        if (manifest.DocumentId != Guid.Empty && document.Id != manifest.DocumentId)
        {
            throw new InvalidDataException("The MERD manifest and document identifiers do not match.");
        }
        // Validate the package against the versions it actually declares before
        // migrations are allowed to rewrite legacy schema versions.
        ValidatePluginRequirements(manifest, document, requireVersionMatch: true);
        document = LegacyDictionaryContentMigrator.Migrate(document);
        document = MerdDocumentMigrator.Migrate(document, manifest.Version);
        var project = new MerdProject { Document = document };

        var assetIds = new HashSet<Guid>();
        var projectAssets = project.Assets.ToBuilder();
        var assetEntries = new Dictionary<string, MerdAssetEntry>(StringComparer.Ordinal);
        var loadedBlobs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var assetEntry in manifest.Assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateAssetEntry(assetEntry, assetIds, assetEntries);

            if (!loadedBlobs.TryGetValue(assetEntry.Sha256, out var data))
            {
                var entry = GetSafeEntry(archive, assetEntry.Entry);
                if (entry.Length != assetEntry.Length)
                {
                    throw new InvalidDataException($"Invalid ZIP length for asset '{assetEntry.FileName}'.");
                }

                await using var assetStream = entry.Open();
                data = GC.AllocateUninitializedArray<byte>(checked((int)assetEntry.Length));
                await assetStream.ReadExactlyAsync(data, cancellationToken).ConfigureAwait(false);
                var hash = Convert.ToHexString(SHA256.HashData(data));
                if (!string.Equals(hash, assetEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Invalid checksum for asset '{assetEntry.FileName}'.");
                }
                loadedBlobs.Add(assetEntry.Sha256, data);
            }

            projectAssets.Add(assetEntry.Id, ProjectAsset.FromOwnedBytes(
                assetEntry.Id,
                assetEntry.FileName,
                assetEntry.MediaType,
                data));
        }

        project = project with { Assets = projectAssets.ToImmutable() };

        // Migrations may legitimately advance a plug-in schema version. The
        // manifest describes the source package, so validate the final document
        // for structural consistency without comparing it to those old versions.
        ValidatePluginRequirements(manifest, document, requireVersionMatch: false);
        var errors = DomainRules.Validate(project);
        if (errors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
        return project;
    }

    private async Task<MerdProject> LoadRevisionAsync(
        string path,
        ZipRevisionIndex index,
        CancellationToken cancellationToken)
    {
        var revision = index.Latest;
        var revisionRoot = $"revisions/{revision.RevisionId:N}";
        var commitBytes = await _revisionStore.ReadEntryAsync(
            path, index, $"{revisionRoot}/commit.json", MaxManifestEntryBytes, cancellationToken).ConfigureAwait(false);
        var commit = JsonSerializer.Deserialize<MerdRevisionCommit>(commitBytes, _json)
            ?? throw new InvalidDataException("Invalid MERD revision commit.");
        if (commit.StorageLayoutVersion != 2 || commit.RevisionId != revision.RevisionId
            || commit.ParentRevisionId != revision.ParentRevisionId)
        {
            throw new InvalidDataException("The MERD revision commit does not match its footer.");
        }
        ValidateInternalPath(commit.ManifestEntry);
        ValidateInternalPath(commit.DocumentEntry);

        var manifestBytes = await _revisionStore.ReadEntryAsync(
            path, index, commit.ManifestEntry, MaxManifestEntryBytes, cancellationToken).ConfigureAwait(false);
        var documentBytes = await _revisionStore.ReadEntryAsync(
            path, index, commit.DocumentEntry, MaxDocumentEntryBytes, cancellationToken).ConfigureAwait(false);
        ValidateCommittedEntry(manifestBytes, commit.ManifestLength, commit.ManifestSha256, "manifest");
        ValidateCommittedEntry(documentBytes, commit.DocumentLength, commit.DocumentSha256, "document");

        var manifest = JsonSerializer.Deserialize<MerdManifest>(manifestBytes, _json)
            ?? throw new InvalidDataException("Invalid MERD manifest.");
        ValidateManifest(manifest);
        if (manifest.StorageLayoutVersion != 2 || manifest.RevisionId != revision.RevisionId
            || manifest.ParentRevisionId != revision.ParentRevisionId
            || !string.Equals(manifest.DocumentEntry, commit.DocumentEntry, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The MERD manifest does not match its revision commit.");
        }
        ValidateDeclaredAssets(manifest);

        var documentJson = JsonNode.Parse(documentBytes)?.AsObject()
            ?? throw new InvalidDataException("Invalid MERD document.");
        LegacyContentJsonConverter.Convert(documentJson);
        var persistenceDocument = documentJson.Deserialize<PersistenceProjectV9>(_json)
            ?? throw new InvalidDataException("Invalid MERD document.");
        var document = PersistenceProjectV9Mapper.ToDomain(persistenceDocument);
        if (manifest.DocumentId != Guid.Empty && document.Id != manifest.DocumentId)
            throw new InvalidDataException("The MERD manifest and document identifiers do not match.");
        ValidatePluginRequirements(manifest, document, requireVersionMatch: true);
        document = LegacyDictionaryContentMigrator.Migrate(document);
        document = MerdDocumentMigrator.Migrate(document, manifest.Version);

        var assets = System.Collections.Immutable.ImmutableDictionary.CreateBuilder<Guid, ProjectAsset>();
        var assetIds = new HashSet<Guid>();
        var assetEntries = new Dictionary<string, MerdAssetEntry>(StringComparer.Ordinal);
        var loadedBlobs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var assetEntry in manifest.Assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateAssetEntry(assetEntry, assetIds, assetEntries);
            if (!loadedBlobs.TryGetValue(assetEntry.Sha256, out var data))
            {
                data = await _revisionStore.ReadEntryAsync(
                    path, index, assetEntry.Entry, DomainRules.MaxAssetBytes, cancellationToken).ConfigureAwait(false);
                if (data.LongLength != assetEntry.Length)
                    throw new InvalidDataException($"Invalid ZIP length for asset '{assetEntry.FileName}'.");
                var hash = Convert.ToHexString(SHA256.HashData(data));
                if (!string.Equals(hash, assetEntry.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Invalid checksum for asset '{assetEntry.FileName}'.");
                loadedBlobs.Add(assetEntry.Sha256, data);
            }
            assets.Add(assetEntry.Id, ProjectAsset.FromOwnedBytes(
                assetEntry.Id, assetEntry.FileName, assetEntry.MediaType, data));
        }

        var project = new MerdProject { Document = document, Assets = assets.ToImmutable() };
        ValidatePluginRequirements(manifest, document, requireVersionMatch: false);
        var errors = DomainRules.Validate(project);
        if (errors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        return project;
    }

    private static void ValidateCommittedEntry(byte[] data, long declaredLength, string declaredHash, string label)
    {
        if (declaredLength != data.LongLength || declaredHash.Length != 64
            || !string.Equals(Convert.ToHexString(SHA256.HashData(data)), declaredHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The committed MERD {label} is invalid.");
        }
    }

    private static void ValidateDeclaredAssets(MerdManifest manifest)
    {
        if (manifest.Assets.Any(asset => asset.Length is < 0 or > DomainRules.MaxAssetBytes))
            throw new InvalidDataException("The MERD package declares an invalid asset length.");
        var declaredAssetBytes = manifest.Assets.Aggregate(0L, (total, asset) => checked(total + asset.Length));
        if (manifest.Assets.Count > DomainRules.MaxAssets || declaredAssetBytes > DomainRules.MaxProjectAssetBytes)
            throw new InvalidDataException("The MERD package exceeds the project asset limits.");
    }

    public async Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);
        var validationErrors = DomainRules.Validate(project);
        if (validationErrors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
        }

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Invalid save path.");
        Directory.CreateDirectory(directory);

        var existingIndex = await _revisionStore.TryOpenLatestAsync(fullPath, cancellationToken).ConfigureAwait(false);
        if (existingIndex is not null)
        {
            if (ShouldCreateBackup(fullPath, project))
                CreateBackupAtomically(fullPath);
            var request = await CreateRevisionRequestAsync(project, existingIndex, fullPath, cancellationToken).ConfigureAwait(false);
            await _revisionStore.AppendAsync(fullPath, request, cancellationToken).ConfigureAwait(false);
            var reopened = await _revisionStore.TryOpenLatestAsync(fullPath, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The appended MERD revision could not be reopened.");
            if (reopened.Latest.RevisionId != request.RevisionId)
                throw new InvalidDataException("The appended MERD revision was not committed.");
            await CompactIfNeededAsync(fullPath, project, reopened, cancellationToken).ConfigureAwait(false);
            return;
        }

        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var request = await CreateRevisionRequestAsync(project, null, temporaryPath, cancellationToken).ConfigureAwait(false);
            await _revisionStore.AppendAsync(temporaryPath, request, cancellationToken).ConfigureAwait(false);
            var reopened = await _revisionStore.TryOpenLatestAsync(temporaryPath, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The new MERD revision could not be reopened.");
            if (reopened.Latest.RevisionId != request.RevisionId)
                throw new InvalidDataException("The new MERD revision was not committed.");
            if (File.Exists(fullPath) && ShouldCreateBackup(fullPath, project)) CreateBackupAtomically(fullPath);
            ReplaceAtomically(temporaryPath, fullPath);
        }
        finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
    }

    private static bool ShouldCreateBackup(string path, MerdProject project)
        => File.Exists(path)
           && project.Document.Settings.CreateBackupOnSave
           && !path.EndsWith(".autosave.merd", StringComparison.OrdinalIgnoreCase);

    private async Task<ZipRevisionWriteRequest> CreateRevisionRequestAsync(
        MerdProject project,
        ZipRevisionIndex? parentIndex,
        string storagePath,
        CancellationToken cancellationToken)
    {
        var revisionId = Guid.NewGuid();
        var parentRevisionId = parentIndex?.Latest.RevisionId;
        var root = $"revisions/{revisionId:N}";
        var documentEntry = $"{root}/document.json";
        var manifestEntry = $"{root}/manifest.json";
        var manifest = CreateManifest(project, documentEntry, revisionId, parentRevisionId);
        var documentBytes = SerializeLimited(
            PersistenceProjectV9Mapper.FromDomain(project.Document), MaxDocumentEntryBytes,
            "The MERD document exceeds the maximum allowed size.");
        var manifestBytes = SerializeLimited(
            manifest, MaxManifestEntryBytes, "The MERD manifest exceeds the maximum allowed size.");
        ValidateWritablePackage(project, documentBytes.LongLength, manifestBytes.LongLength);

        var commit = new MerdRevisionCommit
        {
            RevisionId = revisionId,
            ParentRevisionId = parentRevisionId,
            ManifestEntry = manifestEntry,
            ManifestLength = manifestBytes.LongLength,
            ManifestSha256 = Convert.ToHexString(SHA256.HashData(manifestBytes)),
            DocumentEntry = documentEntry,
            DocumentLength = documentBytes.LongLength,
            DocumentSha256 = Convert.ToHexString(SHA256.HashData(documentBytes)),
            SavedUtc = manifest.SavedUtc
        };
        var commitBytes = SerializeLimited(commit, MaxManifestEntryBytes, "The MERD revision commit is too large.");
        var existingEntries = parentIndex is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(await _revisionStore.ListEntriesAsync(
                storagePath, parentIndex, cancellationToken).ConfigureAwait(false), StringComparer.Ordinal);

        var entries = new List<ZipRevisionEntrySource>
        {
            ByteEntry(documentEntry, documentBytes),
            ByteEntry(manifestEntry, manifestBytes)
        };
        foreach (var assetEntry in manifest.Assets
                     .GroupBy(asset => asset.Sha256, StringComparer.OrdinalIgnoreCase)
                     .Select(group => group.First()))
        {
            if (existingEntries.Contains(assetEntry.Entry)) continue;
            var asset = project.Assets[assetEntry.Id];
            entries.Add(new ZipRevisionEntrySource(
                assetEntry.Entry,
                token => asset.OpenReadAsync(token),
                CompressionLevel.Optimal));
        }
        entries.Add(ByteEntry($"{root}/commit.json", commitBytes));
        return new ZipRevisionWriteRequest(revisionId, entries);
    }

    private MerdManifest CreateManifest(
        MerdProject project,
        string documentEntry,
        Guid revisionId,
        Guid? parentRevisionId)
    {
        var manifest = new MerdManifest
        {
            Format = MerdDocument.FormatIdentifier,
            Version = MerdDocument.CurrentFormatVersion,
            DocumentId = project.Document.Id,
            Title = project.Document.Title,
            DocumentEntry = documentEntry,
            SavedUtc = _clock.UtcNow,
            StorageLayoutVersion = 2,
            RevisionId = revisionId,
            ParentRevisionId = parentRevisionId
        };
        foreach (var requirement in DocumentPluginReferences.Collect(project.Document))
        {
            manifest.Plugins.Add(new MerdPluginRequirementEntry
            {
                PluginId = requirement.PluginId,
                TypeId = requirement.TypeId,
                SchemaVersion = requirement.SchemaVersion,
                Inline = requirement.Scope == PluginDataScope.Inline,
                Scope = ScopeName(requirement.Scope)
            });
        }
        foreach (var asset in project.Assets.Values.OrderBy(asset => asset.Id))
        {
            var hash = asset.Sha256;
            manifest.Assets.Add(new MerdAssetEntry
            {
                Id = asset.Id,
                Entry = $"blobs/sha256/{hash[..2].ToLowerInvariant()}/{hash.ToLowerInvariant()}",
                FileName = Path.GetFileName(asset.FileName),
                MediaType = asset.MediaType,
                Sha256 = hash,
                Length = asset.Length
            });
        }
        return manifest;
    }

    private static ZipRevisionEntrySource ByteEntry(string name, byte[] data)
        => new(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(data, writable: false)));

    private async Task CompactIfNeededAsync(
        string path,
        MerdProject project,
        ZipRevisionIndex index,
        CancellationToken cancellationToken)
    {
        var fileLength = new FileInfo(path).Length;
        var liveUpperBound = checked(index.Latest.SegmentLength
                                     + project.Assets.Values.Sum(asset => asset.Length));
        var unusedLowerBound = Math.Max(0, fileLength - liveUpperBound);
        var tooManyRevisions = index.Segments.Count - 1 > _storageOptions.MaximumObsoleteRevisions;
        var tooMuchUnusedSpace = unusedLowerBound >= _storageOptions.MinimumUnusedBytes
                                 && unusedLowerBound > fileLength * _storageOptions.MaximumUnusedRatio;
        if (!tooManyRevisions && !tooMuchUnusedSpace) return;

        var directory = Path.GetDirectoryName(path) ?? throw new InvalidOperationException("Invalid compaction path.");
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.compact");
        try
        {
            var request = await CreateRevisionRequestAsync(project, null, temporaryPath, cancellationToken).ConfigureAwait(false);
            await _revisionStore.AppendAsync(temporaryPath, request, cancellationToken).ConfigureAwait(false);
            var compactedIndex = await _revisionStore.TryOpenLatestAsync(temporaryPath, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The compacted MERD file has no valid revision.");
            _ = await LoadRevisionAsync(temporaryPath, compactedIndex, cancellationToken).ConfigureAwait(false);
            ReplaceAtomically(temporaryPath, path);
        }
        finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
    }

    private static void CreateBackupAtomically(string sourcePath)
    {
        var backupPath = sourcePath + ".bak";
        var temporaryBackup = backupPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(sourcePath, temporaryBackup, overwrite: false);
            using (var stream = new FileStream(
                       temporaryBackup,
                       FileMode.Open,
                       FileAccess.ReadWrite,
                       FileShare.Read,
                       1,
                       FileOptions.WriteThrough))
            {
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryBackup, backupPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryBackup)) File.Delete(temporaryBackup);
        }
    }

    private static void ReplaceAtomically(string temporaryPath, string destinationPath)
    {
        if (File.Exists(destinationPath))
            File.Replace(temporaryPath, destinationPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else
            File.Move(temporaryPath, destinationPath);
    }

    internal async Task WritePackageAsync(
        string path,
        MerdProject project,
        CancellationToken cancellationToken)
    {
        var manifest = new MerdManifest
        {
            Format = MerdDocument.FormatIdentifier,
            Version = MerdDocument.CurrentFormatVersion,
            DocumentId = project.Document.Id,
            Title = project.Document.Title,
            SavedUtc = _clock.UtcNow
        };
        foreach (var requirement in DocumentPluginReferences.Collect(project.Document))
        {
            manifest.Plugins.Add(new MerdPluginRequirementEntry
            {
                PluginId = requirement.PluginId,
                TypeId = requirement.TypeId,
                SchemaVersion = requirement.SchemaVersion,
                Inline = requirement.Scope == PluginDataScope.Inline,
                Scope = ScopeName(requirement.Scope)
            });
        }

        foreach (var asset in project.Assets.Values.OrderBy(asset => asset.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hash = asset.Sha256;
            var entryName = $"blobs/sha256/{hash[..2].ToLowerInvariant()}/{hash.ToLowerInvariant()}";
            manifest.Assets.Add(new MerdAssetEntry
            {
                Id = asset.Id,
                Entry = entryName,
                FileName = Path.GetFileName(asset.FileName),
                MediaType = asset.MediaType,
                Sha256 = hash,
                Length = asset.Data.Length
            });
        }

        var documentBytes = SerializeLimited(
            PersistenceProjectV9Mapper.FromDomain(project.Document),
            MaxDocumentEntryBytes,
            "The MERD document exceeds the maximum allowed size.");
        var manifestBytes = SerializeLimited(
            manifest,
            MaxManifestEntryBytes,
            "The MERD manifest exceeds the maximum allowed size.");
        ValidateWritablePackage(project, documentBytes.LongLength, manifestBytes.LongLength);

        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var assetEntry in manifest.Assets
                         .GroupBy(asset => asset.Sha256, StringComparer.OrdinalIgnoreCase)
                         .Select(group => group.First()))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await WriteEntryAsync(
                    archive,
                    assetEntry.Entry,
                    project.Assets[assetEntry.Id].Data,
                    cancellationToken).ConfigureAwait(false);
            }

            await WriteEntryAsync(archive, manifest.DocumentEntry, documentBytes, cancellationToken).ConfigureAwait(false);
            await WriteEntryAsync(archive, ManifestEntryName, manifestBytes, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static void ValidateWritablePackage(MerdProject project, long documentLength, long manifestLength)
    {
        if (project.Assets.Count > DomainRules.MaxAssets || project.Assets.Count + 2 > MaxEntries)
        {
            throw new InvalidDataException("The MERD project contains too many package entries.");
        }
        if (documentLength > MaxDocumentEntryBytes)
        {
            throw new InvalidDataException("The MERD document exceeds the maximum allowed size.");
        }
        if (manifestLength > MaxManifestEntryBytes)
        {
            throw new InvalidDataException("The MERD manifest exceeds the maximum allowed size.");
        }

        var expandedLength = checked(documentLength + manifestLength);
        foreach (var asset in project.Assets.Values)
        {
            expandedLength = checked(expandedLength + asset.Data.Length);
            if (expandedLength > MaxPackageBytes)
            {
                throw new InvalidDataException("The expanded MERD project exceeds the maximum allowed size.");
            }
        }
    }


    private static void ValidateArchive(ZipArchive archive)
    {
        if (archive.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException("The MERD package contains too many entries.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        long totalLength = 0;
        foreach (var entry in archive.Entries)
        {
            ValidateInternalPath(entry.FullName);
            if (!names.Add(entry.FullName))
            {
                throw new InvalidDataException($"Duplicate package entry: {entry.FullName}");
            }

            totalLength = checked(totalLength + entry.Length);
            if (totalLength > MaxPackageBytes)
            {
                throw new InvalidDataException("The expanded MERD package exceeds the maximum allowed size.");
            }
        }
    }

    private static void ValidateManifest(MerdManifest manifest)
    {
        manifest.Assets ??= [];
        manifest.Plugins ??= [];
        if (!string.Equals(manifest.Format, MerdDocument.FormatIdentifier, StringComparison.Ordinal)
            || manifest.Version is < 1 or > MerdDocument.CurrentFormatVersion)
        {
            throw new InvalidDataException("Unsupported MERD format.");
        }
        if (manifest.DocumentId == Guid.Empty)
        {
            throw new InvalidDataException("The MERD manifest has no document identifier.");
        }
        ValidateInternalPath(manifest.DocumentEntry);
        if (manifest.Assets.Count > MaxEntries || manifest.Plugins.Count > MaxEntries)
        {
            throw new InvalidDataException("The MERD manifest contains too many records.");
        }
    }

    private static void ValidateAssetEntry(
        MerdAssetEntry asset,
        HashSet<Guid> assetIds,
        Dictionary<string, MerdAssetEntry> entries)
    {
        if (asset.Id == Guid.Empty || !assetIds.Add(asset.Id))
        {
            throw new InvalidDataException($"Duplicate or invalid asset identifier: {asset.Id}");
        }
        ValidateInternalPath(asset.Entry);
        if (!asset.Entry.StartsWith("assets/", StringComparison.Ordinal)
            && !asset.Entry.StartsWith("blobs/sha256/", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Asset entry is outside the assets directory: {asset.Entry}");
        }
        if (entries.TryGetValue(asset.Entry, out var existingEntry)
            && (!string.Equals(existingEntry.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase)
                || existingEntry.Length != asset.Length))
        {
            throw new InvalidDataException($"Conflicting asset package entry: {asset.Entry}");
        }
        entries.TryAdd(asset.Entry, asset);
        if (asset.Length is < 0 or > DomainRules.MaxAssetBytes)
        {
            throw new InvalidDataException($"Invalid asset length: {asset.FileName}");
        }
        if (string.IsNullOrWhiteSpace(asset.FileName) || asset.FileName.Length > 260
            || !string.Equals(Path.GetFileName(asset.FileName), asset.FileName, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Invalid asset file name.");
        }
        if (string.IsNullOrWhiteSpace(asset.MediaType) || asset.MediaType.Length > 255)
        {
            throw new InvalidDataException($"Invalid media type for asset '{asset.FileName}'.");
        }
        if (asset.Sha256.Length != 64 || asset.Sha256.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new InvalidDataException($"Invalid checksum declaration for asset '{asset.FileName}'.");
        }
    }

    private static void ValidatePluginRequirements(
        MerdManifest manifest,
        MerdDocument document,
        bool requireVersionMatch)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var requirement in manifest.Plugins)
        {
            if (!PluginIdentifier(requirement.PluginId) || !PluginIdentifier(requirement.TypeId)
                || requirement.SchemaVersion < 1)
            {
                throw new InvalidDataException("The MERD manifest contains an invalid plug-in requirement.");
            }
            var key = PluginRequirementKey(
                requirement.PluginId,
                requirement.TypeId,
                ParseScope(requirement, manifest.Version));
            if (!declared.Add(key))
            {
                throw new InvalidDataException($"Duplicate plug-in requirement: {key}");
            }
        }

        if (manifest.Version < 4)
        {
            return;
        }

        var actual = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var requirement in DocumentPluginReferences.Collect(document)
                     .Where(requirement => manifest.Version >= 5 || requirement.Scope != PluginDataScope.DocumentState))
        {
            var key = PluginRequirementKey(requirement.PluginId, requirement.TypeId, requirement.Scope);
            if (actual.TryGetValue(key, out var existingVersion)
                && existingVersion != requirement.SchemaVersion)
            {
                throw new InvalidDataException($"The document contains conflicting schema versions for plug-in requirement '{key}'.");
            }

            actual[key] = requirement.SchemaVersion;
        }

        if (actual.Count != declared.Count)
        {
            throw new InvalidDataException("The MERD plug-in requirement inventory does not match the document.");
        }
        foreach (var requirement in manifest.Plugins)
        {
            var key = PluginRequirementKey(
                requirement.PluginId,
                requirement.TypeId,
                ParseScope(requirement, manifest.Version));
            if (!actual.TryGetValue(key, out var version)
                || (requireVersionMatch && version != requirement.SchemaVersion))
            {
                throw new InvalidDataException($"The MERD plug-in requirement '{key}' does not match the document.");
            }
        }
    }

    private static string PluginRequirementKey(string pluginId, string typeId, PluginDataScope scope)
        => $"{CanonicalPluginId(pluginId)}:{CanonicalTypeId(pluginId, typeId)}:{ScopeName(scope)}";

    private static string CanonicalPluginId(string pluginId)
        => string.Equals(pluginId, "dictionary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(pluginId, "merd.dictionary", StringComparison.OrdinalIgnoreCase)
            ? "antoniodim.merd.dictionary"
            : pluginId;

    private static string CanonicalTypeId(string pluginId, string typeId)
        => (string.Equals(pluginId, "dictionary", StringComparison.OrdinalIgnoreCase)
            || string.Equals(pluginId, "merd.dictionary", StringComparison.OrdinalIgnoreCase))
            && string.Equals(typeId, "definitionBlock", StringComparison.OrdinalIgnoreCase)
            ? "definition"
            : typeId;

    private static string ScopeName(PluginDataScope scope)
        => scope switch
        {
            PluginDataScope.Block => "block",
            PluginDataScope.Inline => "inline",
            PluginDataScope.DocumentState => "state",
            _ => throw new ArgumentOutOfRangeException(nameof(scope))
        };

    private static PluginDataScope ParseScope(MerdPluginRequirementEntry requirement, int manifestVersion)
    {
        if (manifestVersion < 5 || string.IsNullOrWhiteSpace(requirement.Scope))
        {
            return requirement.Inline ? PluginDataScope.Inline : PluginDataScope.Block;
        }
        return requirement.Scope switch
        {
            "block" => PluginDataScope.Block,
            "inline" => PluginDataScope.Inline,
            "state" => PluginDataScope.DocumentState,
            _ => throw new InvalidDataException($"Invalid plug-in data scope '{requirement.Scope}'.")
        };
    }

    private static bool PluginIdentifier(string value)
        => !string.IsNullOrWhiteSpace(value)
            && value.Length <= 160
            && char.IsLetterOrDigit(value[0])
            && value.All(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_' or ':');

    private static void ValidateInternalPath(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 1024 || Path.IsPathRooted(name)
            || name.Contains('\\') || name.Split('/').Any(segment => segment is "" or "." or ".."))
        {
            throw new InvalidDataException($"Invalid internal package path: {name}");
        }
    }

    private async Task<T?> DeserializeEntryAsync<T>(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        return await JsonSerializer.DeserializeAsync<T>(stream, _json, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteEntryAsync(
        ZipArchive archive,
        string name,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
    }

    private byte[] SerializeLimited<T>(T value, long maximumBytes, string limitMessage)
    {
        using var memory = new MemoryStream();
        using var limited = new SizeLimitedWriteStream(memory, maximumBytes);
        try
        {
            JsonSerializer.Serialize(limited, value, _json);
            return memory.ToArray();
        }
        catch (SizeLimitExceededException)
        {
            throw new InvalidDataException(limitMessage);
        }
    }

    private static ZipArchiveEntry GetSafeEntry(ZipArchive archive, string name)
    {
        ValidateInternalPath(name);
        return archive.GetEntry(name) ?? throw new InvalidDataException($"Missing package entry: {name}");
    }

    private static string SanitizeExtension(string extension)
    {
        if (extension.Length is < 2 or > 12 || extension.Any(character => !char.IsLetterOrDigit(character) && character != '.'))
        {
            return ".bin";
        }

        return extension.ToLowerInvariant();
    }

    private sealed class SizeLimitedWriteStream(Stream inner, long maximumBytes) : Stream
    {
        private long _written;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }

        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureCapacity(count);
            inner.Write(buffer, offset, count);
            _written += count;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureCapacity(buffer.Length);
            inner.Write(buffer);
            _written += buffer.Length;
        }

        private void EnsureCapacity(int count)
        {
            if (count < 0 || _written > maximumBytes - count)
            {
                throw new SizeLimitExceededException();
            }
        }
    }

    private sealed class SizeLimitExceededException : IOException
    {
    }
}
