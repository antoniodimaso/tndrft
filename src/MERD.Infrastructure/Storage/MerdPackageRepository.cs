using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Extensibility.Documents;

namespace MERD.Infrastructure.Storage;

public sealed class MerdPackageRepository : IProjectRepository
{
    private const string ManifestEntryName = "manifest.json";
    private const long MaxPackageBytes = 512L * 1024L * 1024L;
    private const int MaxEntries = 10_000;
    private readonly JsonSerializerOptions _json = JsonConfiguration.Create(indented: true);

    public async Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("MERD file not found.", path);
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
        if (manifestEntry.Length > 1024L * 1024L)
        {
            throw new InvalidDataException("MERD manifest is too large.");
        }
        var manifest = await DeserializeEntryAsync<MerdManifest>(manifestEntry, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Invalid MERD manifest.");

        ValidateManifest(manifest);

        var documentEntry = GetSafeEntry(archive, manifest.DocumentEntry);
        if (documentEntry.Length > 128L * 1024L * 1024L)
        {
            throw new InvalidDataException("MERD document is too large.");
        }
        var document = await DeserializeEntryAsync<MerdDocument>(documentEntry, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Invalid MERD document.");
        if (manifest.DocumentId != Guid.Empty && document.Id != manifest.DocumentId)
        {
            throw new InvalidDataException("The MERD manifest and document identifiers do not match.");
        }
        document = MerdDocumentMigrator.Migrate(document, manifest.Version);
        var project = new MerdProject { Document = document };

        var assetIds = new HashSet<Guid>();
        var assetEntries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assetEntry in manifest.Assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateAssetEntry(assetEntry, assetIds, assetEntries);

            var entry = GetSafeEntry(archive, assetEntry.Entry);
            if (entry.Length != assetEntry.Length)
            {
                throw new InvalidDataException($"Invalid ZIP length for asset '{assetEntry.FileName}'.");
            }

            await using var assetStream = entry.Open();
            using var memory = new MemoryStream(capacity: checked((int)Math.Min(assetEntry.Length, int.MaxValue)));
            await CopyToLimitedAsync(assetStream, memory, assetEntry.Length, cancellationToken).ConfigureAwait(false);
            var data = memory.ToArray();
            if (data.LongLength != assetEntry.Length)
            {
                throw new InvalidDataException($"Invalid length for asset '{assetEntry.FileName}'.");
            }
            var hash = Convert.ToHexString(SHA256.HashData(data));
            if (!string.Equals(hash, assetEntry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Invalid checksum for asset '{assetEntry.FileName}'.");
            }

            project.Assets.Add(assetEntry.Id, new ProjectAsset
            {
                Id = assetEntry.Id,
                FileName = assetEntry.FileName,
                MediaType = assetEntry.MediaType,
                Sha256 = hash,
                Data = data
            });
        }

        ValidatePluginRequirements(manifest, document);
        var errors = DomainRules.Validate(project);
        if (errors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
        return project;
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

        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await WritePackageAsync(temporaryPath, project, originalPath: fullPath, cancellationToken).ConfigureAwait(false);

            if (File.Exists(fullPath) && project.Document.Settings.CreateBackupOnSave)
            {
                File.Copy(fullPath, fullPath + ".bak", overwrite: true);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    internal async Task WritePackageAsync(
        string path,
        MerdProject project,
        string? originalPath,
        CancellationToken cancellationToken)
    {
        project.Document.FormatVersion = MerdDocument.CurrentFormatVersion;

        var manifest = new MerdManifest
        {
            Format = MerdDocument.FormatIdentifier,
            Version = MerdDocument.CurrentFormatVersion,
            DocumentId = project.Document.Id,
            Title = project.Document.Title,
            SavedUtc = DateTimeOffset.UtcNow,
            OriginalPath = originalPath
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

        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var asset in project.Assets.Values.OrderBy(asset => asset.Id))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var extension = SanitizeExtension(Path.GetExtension(asset.FileName));
                var entryName = $"assets/{asset.Id:N}{extension}";
                var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                await using (var entryStream = entry.Open())
                {
                    await entryStream.WriteAsync(asset.Data, cancellationToken).ConfigureAwait(false);
                }

                var hash = Convert.ToHexString(SHA256.HashData(asset.Data));
                manifest.Assets.Add(new MerdAssetEntry
                {
                    Id = asset.Id,
                    Entry = entryName,
                    FileName = Path.GetFileName(asset.FileName),
                    MediaType = asset.MediaType,
                    Sha256 = hash,
                    Length = asset.Data.LongLength
                });
            }

            await SerializeEntryAsync(archive, manifest.DocumentEntry, project.Document, cancellationToken).ConfigureAwait(false);
            await SerializeEntryAsync(archive, ManifestEntryName, manifest, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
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
        HashSet<string> entries)
    {
        if (asset.Id == Guid.Empty || !assetIds.Add(asset.Id))
        {
            throw new InvalidDataException($"Duplicate or invalid asset identifier: {asset.Id}");
        }
        ValidateInternalPath(asset.Entry);
        if (!asset.Entry.StartsWith("assets/", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Asset entry is outside the assets directory: {asset.Entry}");
        }
        if (!entries.Add(asset.Entry))
        {
            throw new InvalidDataException($"Duplicate asset package entry: {asset.Entry}");
        }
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

    private static void ValidatePluginRequirements(MerdManifest manifest, MerdDocument document)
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

        var actual = DocumentPluginReferences.Collect(document)
            .Where(requirement => manifest.Version >= 5 || requirement.Scope != PluginDataScope.DocumentState)
            .ToDictionary(
                requirement => PluginRequirementKey(requirement.PluginId, requirement.TypeId, requirement.Scope),
                requirement => requirement.SchemaVersion,
                StringComparer.Ordinal);
        if (actual.Count != manifest.Plugins.Count)
        {
            throw new InvalidDataException("The MERD plug-in requirement inventory does not match the document.");
        }
        foreach (var requirement in manifest.Plugins)
        {
            var key = PluginRequirementKey(
                requirement.PluginId,
                requirement.TypeId,
                ParseScope(requirement, manifest.Version));
            if (!actual.TryGetValue(key, out var version) || version != requirement.SchemaVersion)
            {
                throw new InvalidDataException($"The MERD plug-in requirement '{key}' does not match the document.");
            }
        }
    }

    private static string PluginRequirementKey(string pluginId, string typeId, PluginDataScope scope)
        => $"{pluginId}:{typeId}:{ScopeName(scope)}";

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

    private static async Task CopyToLimitedAsync(
        Stream source,
        Stream destination,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return;
            }

            total += read;
            if (total > maximumBytes)
            {
                throw new InvalidDataException("Compressed asset exceeds its declared size.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<T?> DeserializeEntryAsync<T>(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        return await JsonSerializer.DeserializeAsync<T>(stream, _json, cancellationToken).ConfigureAwait(false);
    }

    private async Task SerializeEntryAsync<T>(ZipArchive archive, string name, T value, CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await JsonSerializer.SerializeAsync(stream, value, _json, cancellationToken).ConfigureAwait(false);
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
}
