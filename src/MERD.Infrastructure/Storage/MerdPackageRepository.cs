using System.Buffers;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Infrastructure.Platform;

namespace MERD.Infrastructure.Storage;

public sealed class MerdPackageRepository(IClock? clock = null) : IProjectRepository
{
    internal const string ManifestEntryName = "manifest.json";
    internal const string DocumentEntryName = "document.json";
    private const long MaxPackageBytes = 512L * 1024L * 1024L;
    private const long MaxManifestEntryBytes = 1024L * 1024L;
    private const long MaxDocumentEntryBytes = 128L * 1024L * 1024L;
    private const int MaxEntries = 10_000;
    private const int CopyBufferBytes = 64 * 1024;
    private readonly JsonSerializerOptions _json = JsonConfiguration.Create(indented: true);
    private readonly IClock _clock = clock ?? new SystemClock();

    public async Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists) throw new FileNotFoundException("MERD file not found.", fullPath);
        if (info.Length > MaxPackageBytes)
            throw new InvalidDataException("The MERD package exceeds the 512 MiB physical limit.");

        await using var file = new FileStream(
            fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        var entries = ValidateArchiveShape(archive);

        var manifestBytes = await ReadSmallEntryAsync(
            entries, ManifestEntryName, MaxManifestEntryBytes, cancellationToken).ConfigureAwait(false);
        var manifest = Deserialize<MerdManifest>(manifestBytes, "manifest");
        ValidateManifest(manifest);
        ValidateDeclaredEntries(manifest, entries);

        var documentBytes = await ReadSmallEntryAsync(
            entries, manifest.Document.Entry, MaxDocumentEntryBytes, cancellationToken).ConfigureAwait(false);
        ValidateHashAndLength(documentBytes, manifest.Document.Length, manifest.Document.Sha256, "document");
        var persistence = Deserialize<PersistenceProjectV10>(documentBytes, "document");
        var document = PersistenceProjectV10Mapper.ToDomain(persistence);
        ValidatePluginRequirements(manifest, document);

        foreach (var declared in manifest.Assets
                     .GroupBy(value => value.Entry, StringComparer.Ordinal)
                     .Select(group => group.First()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[declared.Entry];
            await ValidateStreamedEntryAsync(
                entry, declared.Length, declared.Sha256, declared.FileName,
                DomainRules.MaxAssetBytes, cancellationToken).ConfigureAwait(false);
        }
        var assets = new List<ProjectAsset>(manifest.Assets.Count);
        foreach (var declared in manifest.Assets)
        {
            assets.Add(ProjectAsset.FromContent(
                declared.Id,
                declared.FileName,
                declared.MediaType,
                new ZipAssetContent(
                    fullPath, declared.Entry, declared.Length, new ContentHash(declared.Sha256))));
        }

        var project = MerdProject.Rehydrate(document, assets);
        var errors = DomainRules.Validate(project);
        if (errors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        return project;
    }

    public async Task<ProjectSaveResult> SaveAsync(
        string path,
        MerdProject project,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);
        var validationErrors = DomainRules.Validate(project);
        if (validationErrors.Count != 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("Invalid save path.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            var written = await WriteTemporaryAsync(
                temporaryPath, project, cancellationToken).ConfigureAwait(false);
            await ValidateWrittenPackageAsync(
                temporaryPath, project.Document, written, cancellationToken).ConfigureAwait(false);
            await FlushToDiskAsync(temporaryPath, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            var backupPath = ShouldCreateBackup(fullPath, project) ? fullPath + ".bak" : null;
            ReplaceAtomically(temporaryPath, fullPath, backupPath);
            var persisted = RebindPackageAssets(project, fullPath);
            return new ProjectSaveResult(persisted);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private async Task ValidateWrittenPackageAsync(
        string path,
        MerdDocument expectedDocument,
        WrittenPackageValidation expected,
        CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxPackageBytes)
            throw new InvalidDataException("The MERD package exceeds the 512 MiB physical limit.");
        await using var file = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read,
            CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        var entries = ValidateArchiveShape(archive);
        var manifestBytes = await ReadSmallEntryAsync(
            entries, ManifestEntryName, MaxManifestEntryBytes, cancellationToken).ConfigureAwait(false);
        ValidateHashAndLength(
            manifestBytes, expected.ManifestLength, expected.ManifestSha256, "manifest");
        var manifest = Deserialize<MerdManifest>(manifestBytes, "manifest");
        ValidateManifest(manifest);
        ValidateDeclaredEntries(manifest, entries);
        ValidatePluginRequirements(manifest, expectedDocument);

        if (manifest.Document.Length != expected.DocumentLength
            || !HashEquals(manifest.Document.Sha256, expected.DocumentSha256))
            throw new InvalidDataException("The persisted document declaration changed during validation.");
        await ValidateStreamedEntryAsync(
            entries[DocumentEntryName], expected.DocumentLength, expected.DocumentSha256,
            "document", MaxDocumentEntryBytes, cancellationToken).ConfigureAwait(false);

        foreach (var asset in manifest.Assets
                     .GroupBy(value => value.Entry, StringComparer.Ordinal)
                     .Select(group => group.First()))
        {
            await ValidateStreamedEntryAsync(
                entries[asset.Entry], asset.Length, asset.Sha256, asset.FileName,
                DomainRules.MaxAssetBytes, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static MerdProject RebindPackageAssets(MerdProject validated, string packagePath)
        => validated.WithAssets(validated.Assets.ToImmutableDictionary(
            pair => pair.Key,
            pair => ProjectAsset.FromContent(
                pair.Value.Id,
                pair.Value.FileName,
                pair.Value.MediaType,
                new ZipAssetContent(
                    packagePath,
                    AssetEntryName(pair.Value.Sha256),
                    pair.Value.Length,
                    pair.Value.Hash))));

    private async Task<WrittenPackageValidation> WriteTemporaryAsync(
        string temporaryPath,
        MerdProject project,
        CancellationToken cancellationToken)
    {
        var documentBytes = SerializeLimited(
            PersistenceProjectV10Mapper.FromDomain(project.Document),
            MaxDocumentEntryBytes,
            "The MERD document exceeds the maximum allowed size.");
        var manifest = CreateManifest(project, documentBytes);
        var manifestBytes = SerializeLimited(
            manifest, MaxManifestEntryBytes, "The MERD manifest exceeds the maximum allowed size.");
        ValidateWritablePackage(project, documentBytes.LongLength, manifestBytes.LongLength);

        await using var file = new FileStream(
            temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.WriteThrough);
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteBytesAsync(
                archive, ManifestEntryName, manifestBytes, CompressionLevel.Fastest, cancellationToken).ConfigureAwait(false);
            await WriteBytesAsync(
                archive, DocumentEntryName, documentBytes, CompressionLevel.Fastest, cancellationToken).ConfigureAwait(false);

            foreach (var asset in project.Assets.Values
                         .GroupBy(value => value.Sha256, StringComparer.OrdinalIgnoreCase)
                         .Select(group => group.First())
                         .OrderBy(value => value.Sha256, StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entryName = AssetEntryName(asset.Sha256);
                var entry = archive.CreateEntry(entryName, CompressionLevel.NoCompression);
                await using var destination = entry.Open();
                await using var source = await asset.Content.OpenReadAsync(cancellationToken).ConfigureAwait(false);
                var (length, hash) = await CopyAndHashAsync(
                    source, destination, DomainRules.MaxAssetBytes, cancellationToken).ConfigureAwait(false);
                if (length != asset.Length || !HashEquals(hash, asset.Sha256))
                    throw new InvalidDataException($"Asset content changed while saving '{asset.FileName}'.");
            }
        }
        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
        file.Flush(flushToDisk: true);
        return new WrittenPackageValidation(
            documentBytes.LongLength,
            manifest.Document.Sha256,
            manifestBytes.LongLength,
            Convert.ToHexString(SHA256.HashData(manifestBytes)).ToLowerInvariant());
    }

    private MerdManifest CreateManifest(MerdProject project, byte[] documentBytes)
    {
        var manifest = new MerdManifest
        {
            SavedUtc = _clock.UtcNow,
            Document = new MerdDocumentEntry
            {
                Entry = DocumentEntryName,
                Length = documentBytes.LongLength,
                Sha256 = Convert.ToHexString(SHA256.HashData(documentBytes)).ToLowerInvariant()
            }
        };
        foreach (var requirement in DocumentPluginReferences.Collect(project.Document))
        {
            manifest.Plugins.Add(new MerdPluginRequirementEntry
            {
                PluginId = requirement.PluginId,
                TypeId = requirement.TypeId,
                SchemaVersion = requirement.SchemaVersion,
                Scope = ScopeName(requirement.Scope)
            });
        }
        foreach (var asset in project.Assets.Values.OrderBy(value => value.Id))
        {
            var hash = asset.Sha256.ToLowerInvariant();
            manifest.Assets.Add(new MerdAssetEntry
            {
                Id = asset.Id,
                Entry = AssetEntryName(hash),
                FileName = Path.GetFileName(asset.FileName),
                MediaType = asset.MediaType,
                Sha256 = hash,
                Length = asset.Length
            });
        }
        return manifest;
    }

    private static Dictionary<string, ZipArchiveEntry> ValidateArchiveShape(ZipArchive archive)
    {
        if (archive.Entries.Count is < 2 or > MaxEntries)
            throw new InvalidDataException("The MERD package contains an invalid number of entries.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        var portableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expandedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            ValidateInternalPath(entry.FullName);
            if (!entries.TryAdd(entry.FullName, entry) || !portableNames.Add(entry.FullName))
                throw new InvalidDataException($"Duplicate or ambiguous ZIP entry '{entry.FullName}'.");
            try { expandedBytes = checked(expandedBytes + entry.Length); }
            catch (OverflowException exception)
            {
                throw new InvalidDataException("The expanded MERD package size overflows.", exception);
            }
            if (expandedBytes > MaxPackageBytes)
                throw new InvalidDataException("The expanded MERD package exceeds the safety limit.");
        }
        return entries;
    }

    private static void ValidateDeclaredEntries(
        MerdManifest manifest,
        Dictionary<string, ZipArchiveEntry> entries)
    {
        var expected = new HashSet<string>(StringComparer.Ordinal)
        {
            ManifestEntryName,
            DocumentEntryName
        };
        if (!string.Equals(manifest.Document.Entry, DocumentEntryName, StringComparison.Ordinal))
            throw new InvalidDataException("The MERD manifest declares an invalid document entry.");
        if (!entries.TryGetValue(DocumentEntryName, out var documentEntry)
            || documentEntry.Length != manifest.Document.Length)
            throw new InvalidDataException("The declared MERD document entry is missing or has the wrong length.");

        var assetIds = new HashSet<Guid>();
        long assetBytes = 0;
        foreach (var asset in manifest.Assets)
        {
            ValidateAssetDeclaration(asset, assetIds);
            expected.Add(asset.Entry);
            if (!entries.TryGetValue(asset.Entry, out var entry) || entry.Length != asset.Length)
                throw new InvalidDataException($"Missing or invalid asset entry '{asset.Entry}'.");
            try { assetBytes = checked(assetBytes + asset.Length); }
            catch (OverflowException exception)
            {
                throw new InvalidDataException("The declared asset size overflows.", exception);
            }
        }
        if (assetBytes > DomainRules.MaxProjectAssetBytes)
            throw new InvalidDataException("The declared assets exceed the project limit.");
        if (entries.Keys.Any(name => !expected.Contains(name)) || entries.Count != expected.Count)
            throw new InvalidDataException("The MERD package contains an unexpected entry.");
    }

    private static void ValidateManifest(MerdManifest manifest)
    {
        manifest.Assets ??= [];
        manifest.Plugins ??= [];
        if (!string.Equals(manifest.Format, PersistenceFormatV10.Identifier, StringComparison.Ordinal)
            || manifest.Version != PersistenceFormatV10.Version)
            throw new InvalidDataException("Unsupported MERD format. Expected v10.");
        if (manifest.Document is null
            || manifest.Document.Length is < 0 or > MaxDocumentEntryBytes
            || !ValidSha256(manifest.Document.Sha256))
            throw new InvalidDataException("The MERD manifest has an invalid document declaration.");
        if (manifest.Assets.Count > DomainRules.MaxAssets || manifest.Plugins.Count > MaxEntries)
            throw new InvalidDataException("The MERD manifest contains too many records.");
    }

    private static void ValidateAssetDeclaration(MerdAssetEntry asset, HashSet<Guid> assetIds)
    {
        if (asset.Id == Guid.Empty || !assetIds.Add(asset.Id))
            throw new InvalidDataException("The MERD manifest contains a duplicate or invalid asset identifier.");
        if (asset.Length is < 0 or > DomainRules.MaxAssetBytes || !ValidSha256(asset.Sha256))
            throw new InvalidDataException("The MERD manifest contains an invalid asset declaration.");
        if (!string.Equals(asset.Entry, AssetEntryName(asset.Sha256), StringComparison.Ordinal))
            throw new InvalidDataException("An asset is not stored at its content-addressed path.");
        if (string.IsNullOrWhiteSpace(asset.FileName) || asset.FileName.Length > 260
            || !string.Equals(Path.GetFileName(asset.FileName), asset.FileName, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(asset.MediaType) || asset.MediaType.Length > 255)
            throw new InvalidDataException("The MERD manifest contains invalid asset metadata.");
    }

    private static async Task<byte[]> ReadSmallEntryAsync(
        Dictionary<string, ZipArchiveEntry> entries,
        string name,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        if (!entries.TryGetValue(name, out var entry))
            throw new InvalidDataException($"Missing MERD entry '{name}'.");
        if (entry.Length < 0 || entry.Length > maximumBytes || entry.Length > int.MaxValue)
            throw new InvalidDataException($"MERD entry '{name}' exceeds its size limit.");
        await using var stream = entry.Open();
        using var memory = new MemoryStream((int)entry.Length);
        await stream.CopyToAsync(memory, CopyBufferBytes, cancellationToken).ConfigureAwait(false);
        if (memory.Length != entry.Length)
            throw new InvalidDataException($"MERD entry '{name}' has an inconsistent length.");
        return memory.ToArray();
    }

    private T Deserialize<T>(byte[] bytes, string label)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes, _json)
                ?? throw new InvalidDataException($"Invalid MERD {label}.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Invalid MERD {label} JSON.", exception);
        }
    }

    private static async Task ValidateStreamedEntryAsync(
        ZipArchiveEntry entry,
        long expectedLength,
        string expectedHash,
        string label,
        long maximumLength,
        CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        var (length, hash) = await CopyAndHashAsync(
            stream, Stream.Null, maximumLength, cancellationToken).ConfigureAwait(false);
        if (length != expectedLength || !HashEquals(hash, expectedHash))
            throw new InvalidDataException($"Asset '{label}' failed length or SHA-256 validation.");
    }

    private static async Task<(long Length, string Hash)> CopyAndHashAsync(
        Stream source,
        Stream destination,
        long maximumLength,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferBytes);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long length = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, CopyBufferBytes), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                try { length = checked(length + read); }
                catch (OverflowException exception)
                {
                    throw new InvalidDataException("Stream length overflow.", exception);
                }
                if (length > maximumLength)
                    throw new InvalidDataException("A package entry exceeds its expanded-size limit.");
                hash.AppendData(buffer, 0, read);
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
            return (length, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task WriteBytesAsync(
        ZipArchive archive,
        string name,
        byte[] bytes,
        CompressionLevel compression,
        CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(name, compression);
        await using var stream = entry.Open();
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private static async Task FlushToDiskAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 1, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static void ReplaceAtomically(string temporaryPath, string destinationPath, string? backupPath)
    {
        if (File.Exists(destinationPath))
            File.Replace(temporaryPath, destinationPath, backupPath, ignoreMetadataErrors: true);
        else
            File.Move(temporaryPath, destinationPath);
    }

    private static bool ShouldCreateBackup(string path, MerdProject project)
        => File.Exists(path)
           && project.Document.Settings.CreateBackupOnSave
           && !path.EndsWith(".autosave.merd", StringComparison.OrdinalIgnoreCase);

    private static void ValidateWritablePackage(MerdProject project, long documentLength, long manifestLength)
    {
        if (project.Assets.Count + 2 > MaxEntries)
            throw new InvalidDataException("The MERD project contains too many package entries.");
        try
        {
            var expanded = checked(documentLength + manifestLength);
            foreach (var asset in project.Assets.Values)
                expanded = checked(expanded + asset.Length);
            if (expanded > MaxPackageBytes)
                throw new InvalidDataException("The expanded MERD project exceeds the safety limit.");
        }
        catch (OverflowException exception)
        {
            throw new InvalidDataException("The MERD project size overflows.", exception);
        }
    }

    private static void ValidateHashAndLength(byte[] bytes, long length, string hash, string label)
    {
        if (bytes.LongLength != length
            || !HashEquals(Convert.ToHexString(SHA256.HashData(bytes)), hash))
            throw new InvalidDataException($"The MERD {label} failed length or SHA-256 validation.");
    }

    private static string AssetEntryName(string hash)
    {
        if (!ValidSha256(hash)) throw new InvalidDataException("Invalid SHA-256 asset identifier.");
        var canonical = hash.ToLowerInvariant();
        return $"assets/sha256/{canonical[..2]}/{canonical}";
    }

    private static bool ValidSha256(string? hash)
        => hash is { Length: 64 } && hash.All(Uri.IsHexDigit);

    private static bool HashEquals(string actual, string expected)
        => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

    private static void ValidateInternalPath(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 1024 || Path.IsPathRooted(name)
            || name.Contains('\\') || name.EndsWith('/')
            || name.Split('/').Any(segment => segment is "" or "." or ".."))
            throw new InvalidDataException($"Invalid internal package path '{name}'.");
    }

    private static void ValidatePluginRequirements(MerdManifest manifest, MerdDocument document)
    {
        var declared = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var requirement in manifest.Plugins)
        {
            if (!PluginIdentifier(requirement.PluginId) || !PluginIdentifier(requirement.TypeId)
                || requirement.SchemaVersion < 1)
                throw new InvalidDataException("The MERD manifest contains an invalid plug-in requirement.");
            var key = PluginRequirementKey(requirement.PluginId, requirement.TypeId, ParseScope(requirement.Scope));
            if (!declared.TryAdd(key, requirement.SchemaVersion))
                throw new InvalidDataException($"Duplicate plug-in requirement '{key}'.");
        }

        var actual = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var requirement in DocumentPluginReferences.Collect(document))
        {
            var key = PluginRequirementKey(requirement.PluginId, requirement.TypeId, requirement.Scope);
            if (!actual.TryAdd(key, requirement.SchemaVersion)
                && actual[key] != requirement.SchemaVersion)
                throw new InvalidDataException($"Conflicting plug-in schema requirement '{key}'.");
        }
        if (actual.Count != declared.Count || actual.Any(pair => !declared.TryGetValue(pair.Key, out var value) || value != pair.Value))
            throw new InvalidDataException("The plug-in inventory does not match the document.");
    }

    private static string PluginRequirementKey(string pluginId, string typeId, PluginDataScope scope)
        => $"{pluginId}:{typeId}:{ScopeName(scope)}";

    private static string ScopeName(PluginDataScope scope) => scope switch
    {
        PluginDataScope.Block => "block",
        PluginDataScope.Inline => "inline",
        PluginDataScope.DocumentState => "state",
        _ => throw new ArgumentOutOfRangeException(nameof(scope))
    };

    private static PluginDataScope ParseScope(string scope) => scope switch
    {
        "block" => PluginDataScope.Block,
        "inline" => PluginDataScope.Inline,
        "state" => PluginDataScope.DocumentState,
        _ => throw new InvalidDataException($"Invalid plug-in scope '{scope}'.")
    };

    private static bool PluginIdentifier(string value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 160
           && char.IsLetterOrDigit(value[0])
           && value.All(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_');

    private byte[] SerializeLimited<T>(T value, long maximumBytes, string message)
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
            throw new InvalidDataException(message);
        }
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
            if (count < 0 || _written > maximumBytes - count) throw new SizeLimitExceededException();
        }
    }

    private sealed class SizeLimitExceededException : IOException;

    private sealed record WrittenPackageValidation(
        long DocumentLength,
        string DocumentSha256,
        long ManifestLength,
        string ManifestSha256);
}
