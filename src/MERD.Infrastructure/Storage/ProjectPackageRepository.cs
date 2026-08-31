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

/// <summary>Application-facing repository for readable v11 and writable v12 packages.</summary>
public sealed class ProjectPackageRepository(
    IClock? clock = null,
    IPluginSearchTextProvider? searchTextProvider = null) : IProjectRepository
{
    internal const string ManifestEntryName = "manifest.json";
    internal const string DatabaseEntryName = PersistenceFormatV11.DatabaseEntryName;
    private const long MaxPackageBytes = 512L * 1024L * 1024L;
    private const long MaxManifestBytes = 1024L * 1024L;
    private const long MaxDatabaseBytes = 128L * 1024L * 1024L;
    private const int MaxEntries = 10_000;
    private const int BufferBytes = 64 * 1024;
    private readonly JsonSerializerOptions _json = JsonConfiguration.Create(indented: true);
    private readonly IClock _clock = clock ?? new SystemClock();
    private readonly IPluginSearchTextProvider? _searchTextProvider = searchTextProvider;

    public async Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists) throw new FileNotFoundException("MERD file not found.", fullPath);
        if (AppendOnlyProjectContainer.LooksLikeV12(fullPath))
            return await AppendOnlyProjectContainer.LoadAsync(fullPath, cancellationToken).ConfigureAwait(false);
        return await LoadV11Async(fullPath, info, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DocumentProject> LoadV11Async(string fullPath, FileInfo info, CancellationToken cancellationToken)
    {
        if (info.Length > MaxPackageBytes)
            throw new InvalidDataException("The MERD package exceeds the 512 MiB physical limit.");

        await using var file = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            BufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        var entries = ValidateArchiveShape(archive);
        var manifest = Deserialize<LegacyPackageManifestV11>(
            await ReadEntryAsync(entries, ManifestEntryName, MaxManifestBytes, cancellationToken).ConfigureAwait(false),
            "manifest");
        ValidateManifest(manifest);
        ValidateDeclaredEntries(manifest, entries);

        var databaseBytes = await ReadEntryAsync(entries, DatabaseEntryName, MaxDatabaseBytes, cancellationToken).ConfigureAwait(false);
        ValidateHashAndLength(databaseBytes, manifest.Database.Length, manifest.Database.Sha256, "database");
        var temporaryDatabase = Path.Combine(Path.GetTempPath(), $"merd-v11-{Guid.NewGuid():N}.db");
        try
        {
            await File.WriteAllBytesAsync(temporaryDatabase, databaseBytes, cancellationToken).ConfigureAwait(false);
            var project = SqliteProjectDatabase.Load(
                temporaryDatabase,
                Path.GetTempPath(),
                asset => new ZipAssetContent(fullPath, asset.RelativePath.Replace(Path.DirectorySeparatorChar, '/').Insert(0, "assets/"), asset.Length, new ContentHash(asset.Sha256)));
            ValidatePluginRequirements(manifest, project.Document);
            ValidateDatabaseAssets(manifest, project);
            var errors = DomainRules.Validate(project);
            if (errors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));
            foreach (var asset in manifest.Assets.GroupBy(value => value.Entry, StringComparer.Ordinal).Select(group => group.First()))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ValidateStreamedEntryAsync(entries[asset.Entry], asset.Length, asset.Sha256, asset.FileName, DomainRules.MaxAssetBytes, cancellationToken).ConfigureAwait(false);
            }
            return project;
        }
        finally
        {
            DeleteArtifact(temporaryDatabase);
        }
    }

    public async Task<ProjectSaveResult> SaveAsync(
        string path,
        DocumentProject project,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);
        var errors = DomainRules.Validate(project);
        if (errors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Invalid save path.");
        Directory.CreateDirectory(directory);

        if (File.Exists(fullPath) && AppendOnlyProjectContainer.LooksLikeV12(fullPath))
        {
            await AppendOnlyProjectContainer.AppendAsync(fullPath, project, revision: 0, cancellationToken).ConfigureAwait(false);
            if (await AppendOnlyProjectContainer.NeedsCompactionAsync(fullPath, cancellationToken).ConfigureAwait(false))
            {
                var temporaryCompaction = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.compact.tmp");
                try
                {
                    await AppendOnlyProjectContainer.CompactAsync(temporaryCompaction, project, revision: 0, cancellationToken).ConfigureAwait(false);
                    ReplaceAtomically(temporaryCompaction, fullPath, backupPath: null);
                }
                finally { DeleteArtifact(temporaryCompaction); }
            }
            return new ProjectSaveResult(await AppendOnlyProjectContainer.RebindAssetsAsync(fullPath, project, cancellationToken).ConfigureAwait(false));
        }

        var temporaryPackage = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.v12.tmp");
        try
        {
            await AppendOnlyProjectContainer.SaveAsync(temporaryPackage, project, revision: 0, cancellationToken).ConfigureAwait(false);
            await AppendOnlyProjectContainer.ValidateAsync(temporaryPackage, project, cancellationToken).ConfigureAwait(false);
            await FlushToDiskAsync(temporaryPackage, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var backupPath = ShouldCreateBackup(fullPath, project) ? fullPath + ".bak" : null;
            ReplaceAtomically(temporaryPackage, fullPath, backupPath);
            return new ProjectSaveResult(await AppendOnlyProjectContainer.RebindAssetsAsync(fullPath, project, cancellationToken).ConfigureAwait(false));
        }
        finally { DeleteArtifact(temporaryPackage); }
    }

    public static async Task CompactAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!AppendOnlyProjectContainer.LooksLikeV12(fullPath))
            throw new InvalidDataException("Only v12 packages can be compacted.");
        var project = await AppendOnlyProjectContainer.LoadAsync(fullPath, cancellationToken).ConfigureAwait(false);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Invalid package path.");
        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.compact.tmp");
        try
        {
            await AppendOnlyProjectContainer.CompactAsync(temporary, project, revision: 0, cancellationToken).ConfigureAwait(false);
            ReplaceAtomically(temporary, fullPath, backupPath: null);
        }
        finally { DeleteArtifact(temporary); }
    }

    // Kept internal for migration/compatibility verification. The application
    // never calls this path; all normal writes use v12.
    internal Task<ProjectSaveResult> SaveV11CompatibilityAsync(
        string path,
        DocumentProject project,
        CancellationToken cancellationToken = default)
        => SaveV11Async(path, project, cancellationToken);

    private async Task<ProjectSaveResult> SaveV11Async(
        string path,
        DocumentProject project,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);
        var errors = DomainRules.Validate(project);
        if (errors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Invalid save path.");
        Directory.CreateDirectory(directory);
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"merd-v11-{Guid.NewGuid():N}");
        var temporaryDatabase = Path.Combine(temporaryRoot, DatabaseEntryName);
        var temporaryAssets = Path.Combine(temporaryRoot, "assets");
        var temporaryPackage = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(temporaryRoot);
            await SqliteProjectDatabase.CreateOrReplaceAsync(
                temporaryDatabase,
                project,
                revision: 0,
                temporaryAssets,
                _searchTextProvider,
                cancellationToken).ConfigureAwait(false);
            var databaseBytes = await File.ReadAllBytesAsync(temporaryDatabase, cancellationToken).ConfigureAwait(false);
            if (databaseBytes.LongLength > MaxDatabaseBytes)
                throw new InvalidDataException("The v11 database exceeds the maximum allowed size.");
            var manifest = CreateManifest(project, databaseBytes);
            var manifestBytes = SerializeLimited(manifest, MaxManifestBytes, "The MERD manifest exceeds the maximum allowed size.");
            ValidateWritablePackage(project, databaseBytes.LongLength, manifestBytes.LongLength);

            await using (var file = new FileStream(temporaryPackage, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                             BufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.WriteThrough))
            {
                using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
                await WriteBytesAsync(archive, ManifestEntryName, manifestBytes, CompressionLevel.Fastest, cancellationToken).ConfigureAwait(false);
                await WriteBytesAsync(archive, DatabaseEntryName, databaseBytes, CompressionLevel.Fastest, cancellationToken).ConfigureAwait(false);
                foreach (var asset in project.Assets.Values.GroupBy(value => value.Sha256, StringComparer.OrdinalIgnoreCase)
                             .Select(group => group.First()).OrderBy(value => value.Sha256, StringComparer.OrdinalIgnoreCase))
                {
                    var sourcePath = Path.Combine(temporaryAssets, SqliteProjectDatabaseAssetPath(asset.Sha256));
                    var entry = archive.CreateEntry(AssetEntryName(asset.Sha256), CompressionLevel.NoCompression);
                    await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await using var destination = entry.Open();
                    await source.CopyToAsync(destination, BufferBytes, cancellationToken).ConfigureAwait(false);
                }
                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                file.Flush(flushToDisk: true);
            }
            await ValidateWrittenPackageAsync(temporaryPackage, project, cancellationToken).ConfigureAwait(false);
            await FlushToDiskAsync(temporaryPackage, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var backupPath = ShouldCreateBackup(fullPath, project) ? fullPath + ".bak" : null;
            ReplaceAtomically(temporaryPackage, fullPath, backupPath);
            return new ProjectSaveResult(RebindPackageAssets(project, fullPath));
        }
        finally
        {
            DeleteArtifact(temporaryPackage);
            DeleteDirectoryArtifact(temporaryRoot);
        }
    }

    private async Task ValidateWrittenPackageAsync(string path, DocumentProject project, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        var entries = ValidateArchiveShape(archive);
        var manifest = Deserialize<LegacyPackageManifestV11>(await ReadEntryAsync(entries, ManifestEntryName, MaxManifestBytes, cancellationToken).ConfigureAwait(false), "manifest");
        ValidateManifest(manifest);
        ValidateDeclaredEntries(manifest, entries);
        if (manifest.DocumentId != project.Document.Id) throw new InvalidDataException("The v11 manifest document identifier changed during validation.");
        ValidatePluginRequirements(manifest, project.Document);
        await ValidateStreamedEntryAsync(entries[DatabaseEntryName], manifest.Database.Length, manifest.Database.Sha256, "database", MaxDatabaseBytes, cancellationToken).ConfigureAwait(false);
        foreach (var asset in manifest.Assets.GroupBy(value => value.Entry, StringComparer.Ordinal).Select(group => group.First()))
            await ValidateStreamedEntryAsync(entries[asset.Entry], asset.Length, asset.Sha256, asset.FileName, DomainRules.MaxAssetBytes, cancellationToken).ConfigureAwait(false);
    }

    private LegacyPackageManifestV11 CreateManifest(DocumentProject project, byte[] databaseBytes)
    {
        var manifest = new LegacyPackageManifestV11
        {
            SavedUtc = _clock.UtcNow,
            DocumentId = project.Document.Id,
            Database = new LegacyDatabaseEntryV11
            {
                Entry = DatabaseEntryName,
                Length = databaseBytes.LongLength,
                Sha256 = Convert.ToHexString(SHA256.HashData(databaseBytes)).ToLowerInvariant()
            }
        };
        foreach (var requirement in DocumentPluginReferences.Collect(project.Document))
            manifest.Plugins.Add(new LegacyPluginRequirementEntryV11
            {
                PluginId = requirement.PluginId, TypeId = requirement.TypeId,
                SchemaVersion = requirement.SchemaVersion, Scope = ScopeName(requirement.Scope)
            });
        foreach (var asset in project.Assets.Values.OrderBy(value => value.Id))
            manifest.Assets.Add(new LegacyAssetEntryV11
            {
                Id = asset.Id, Entry = AssetEntryName(asset.Sha256), FileName = Path.GetFileName(asset.FileName),
                MediaType = asset.MediaType, Sha256 = asset.Sha256.ToLowerInvariant(), Length = asset.Length
            });
        return manifest;
    }

    private static Dictionary<string, ZipArchiveEntry> ValidateArchiveShape(ZipArchive archive)
    {
        if (archive.Entries.Count is < 2 or > MaxEntries) throw new InvalidDataException("The MERD package contains an invalid number of entries.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        var portableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        try
        {
            foreach (var entry in archive.Entries)
            {
                ValidateInternalPath(entry.FullName);
                if (!entries.TryAdd(entry.FullName, entry) || !portableNames.Add(entry.FullName)) throw new InvalidDataException($"Duplicate or ambiguous ZIP entry '{entry.FullName}'.");
                expanded = checked(expanded + entry.Length);
                if (expanded > MaxPackageBytes) throw new InvalidDataException("The expanded MERD package exceeds the safety limit.");
            }
        }
        catch (OverflowException exception)
        {
            throw new InvalidDataException("The expanded MERD package size overflows the safety limit.", exception);
        }
        return entries;
    }

    private static void ValidateManifest(LegacyPackageManifestV11 manifest)
    {
        manifest.Assets ??= [];
        manifest.Plugins ??= [];
        if (!string.Equals(manifest.Format, PersistenceFormatV11.Identifier, StringComparison.Ordinal) || manifest.Version != PersistenceFormatV11.Version)
        {
            if (manifest.Version == PersistenceFormatV10.Version)
                throw new InvalidDataException("This MERD package is v10. Open it with the external v10-to-v11 migration tool before using it in MERD 0.9.");
            throw new InvalidDataException("Unsupported MERD format. Expected v11.");
        }
        if (manifest.DocumentId == Guid.Empty || manifest.Revision < 0 || manifest.Database is null || manifest.Validation is null
            || !string.Equals(manifest.Database.Entry, DatabaseEntryName, StringComparison.Ordinal)
            || manifest.Database.Length is < 0 or > MaxDatabaseBytes || !ValidSha256(manifest.Database.Sha256)
            || !string.Equals(manifest.Validation.DatabaseSchema, "sqlite-user-version-1", StringComparison.Ordinal)
            || !string.Equals(manifest.Validation.AssetAddressing, "sha256", StringComparison.Ordinal)
            || !string.Equals(manifest.Validation.RequiredMigration, "none", StringComparison.Ordinal))
            throw new InvalidDataException("The v11 manifest has an invalid database declaration.");
        if (manifest.Assets.Count > DomainRules.MaxAssets || manifest.Plugins.Count > MaxEntries) throw new InvalidDataException("The v11 manifest contains too many records.");
    }

    private static void ValidateDeclaredEntries(LegacyPackageManifestV11 manifest, Dictionary<string, ZipArchiveEntry> entries)
    {
        var expected = new HashSet<string>(StringComparer.Ordinal) { ManifestEntryName, DatabaseEntryName };
        if (!entries.TryGetValue(DatabaseEntryName, out var database) || database.Length != manifest.Database.Length) throw new InvalidDataException("The declared v11 database entry is missing or has the wrong length.");
        var ids = new HashSet<Guid>();
        long bytes = 0;
        foreach (var asset in manifest.Assets)
        {
            if (asset.Id == Guid.Empty || !ids.Add(asset.Id)) throw new InvalidDataException("The v11 manifest contains a duplicate or invalid asset identifier.");
            if (asset.Length is < 0 or > DomainRules.MaxAssetBytes || !ValidSha256(asset.Sha256) || !string.Equals(asset.Entry, AssetEntryName(asset.Sha256), StringComparison.Ordinal)) throw new InvalidDataException("The v11 manifest contains an invalid asset declaration.");
            if (string.IsNullOrWhiteSpace(asset.FileName) || asset.FileName.Length > 260 || !string.Equals(Path.GetFileName(asset.FileName), asset.FileName, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(asset.MediaType) || asset.MediaType.Length > 255) throw new InvalidDataException("The v11 manifest contains invalid asset metadata.");
            expected.Add(asset.Entry);
            if (!entries.TryGetValue(asset.Entry, out var entry) || entry.Length != asset.Length) throw new InvalidDataException($"Missing or invalid asset entry '{asset.Entry}'.");
            try { bytes = checked(bytes + asset.Length); }
            catch (OverflowException exception) { throw new InvalidDataException("The v11 asset size overflows the safety limit.", exception); }
        }
        if (bytes > DomainRules.MaxProjectAssetBytes || entries.Keys.Any(name => !expected.Contains(name)) || entries.Count != expected.Count) throw new InvalidDataException("The v11 package contains an unexpected entry or exceeds the asset limit.");
    }

    private static void ValidateDatabaseAssets(LegacyPackageManifestV11 manifest, DocumentProject project)
    {
        var expected = manifest.Assets.ToDictionary(asset => asset.Id);
        if (expected.Count != project.Assets.Count || project.Assets.Any(pair => !expected.TryGetValue(pair.Key, out var asset) || !HashEquals(pair.Value.Sha256, asset.Sha256) || pair.Value.Length != asset.Length || !string.Equals(Path.GetFileName(pair.Value.FileName), asset.FileName, StringComparison.Ordinal)))
            throw new InvalidDataException("The v11 database asset catalog does not match the manifest.");
    }

    private static DocumentProject RebindPackageAssets(DocumentProject project, string packagePath)
        => project.WithAssets(project.Assets.ToImmutableDictionary(pair => pair.Key, pair => ProjectAsset.FromContent(pair.Value.Id, pair.Value.FileName, pair.Value.MediaType, new ZipAssetContent(packagePath, AssetEntryName(pair.Value.Sha256), pair.Value.Length, pair.Value.Hash))));

    private static async Task<byte[]> ReadEntryAsync(Dictionary<string, ZipArchiveEntry> entries, string name, long maxBytes, CancellationToken cancellationToken)
    {
        if (!entries.TryGetValue(name, out var entry)) throw new InvalidDataException($"Missing MERD entry '{name}'.");
        if (entry.Length < 0 || entry.Length > maxBytes || entry.Length > int.MaxValue) throw new InvalidDataException($"MERD entry '{name}' exceeds its size limit.");
        await using var source = entry.Open();
        using var memory = new MemoryStream((int)entry.Length);
        await source.CopyToAsync(memory, BufferBytes, cancellationToken).ConfigureAwait(false);
        if (memory.Length != entry.Length) throw new InvalidDataException($"MERD entry '{name}' has an inconsistent length.");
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

    private static async Task ValidateStreamedEntryAsync(ZipArchiveEntry entry, long expectedLength, string expectedHash, string label, long maxLength, CancellationToken cancellationToken)
    {
        await using var source = entry.Open();
        var (length, hash) = await CopyAndHashAsync(source, Stream.Null, maxLength, cancellationToken).ConfigureAwait(false);
        if (length != expectedLength || !HashEquals(hash, expectedHash)) throw new InvalidDataException($"Package entry '{label}' failed length or SHA-256 validation.");
    }

    private static async Task<(long Length, string Hash)> CopyAndHashAsync(Stream source, Stream destination, long maxLength, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferBytes);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long length = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, BufferBytes), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                length = checked(length + read);
                if (length > maxLength) throw new InvalidDataException("A package entry exceeds its expanded-size limit.");
                hash.AppendData(buffer, 0, read);
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
            return (length, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static async Task WriteBytesAsync(ZipArchive archive, string name, byte[] bytes, CompressionLevel compression, CancellationToken cancellationToken)
    {
        await using var stream = archive.CreateEntry(name, compression).Open();
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private static async Task FlushToDiskAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static void ReplaceAtomically(string temporaryPath, string destinationPath, string? backupPath)
    {
        if (File.Exists(destinationPath)) File.Replace(temporaryPath, destinationPath, backupPath, ignoreMetadataErrors: true);
        else File.Move(temporaryPath, destinationPath);
    }

    private static bool ShouldCreateBackup(string path, DocumentProject project) => File.Exists(path) && project.Document.Settings.CreateBackupOnSave && !path.EndsWith(".autosave.merd", StringComparison.OrdinalIgnoreCase);

    private static void ValidateWritablePackage(DocumentProject project, long databaseLength, long manifestLength)
    {
        if (project.Assets.Count + 2 > MaxEntries) throw new InvalidDataException("The MERD project contains too many package entries.");
        try
        {
            var expanded = checked(databaseLength + manifestLength);
            foreach (var asset in project.Assets.Values) expanded = checked(expanded + asset.Length);
            if (expanded > MaxPackageBytes) throw new InvalidDataException("The expanded MERD project exceeds the safety limit.");
        }
        catch (OverflowException exception)
        {
            throw new InvalidDataException("The MERD project size overflows the safety limit.", exception);
        }
    }

    private static string SqliteProjectDatabaseAssetPath(string hash) => $"sha256/{hash[..2].ToLowerInvariant()}/{hash.ToLowerInvariant()}";
    private static string AssetEntryName(string hash) => $"assets/{SqliteProjectDatabaseAssetPath(hash)}";
    private static bool ValidSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static bool HashEquals(string actual, string expected) => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    private static void ValidateHashAndLength(byte[] bytes, long length, string hash, string label) { if (bytes.LongLength != length || !HashEquals(Convert.ToHexString(SHA256.HashData(bytes)), hash)) throw new InvalidDataException($"The MERD {label} failed length or SHA-256 validation."); }
    private static void ValidateInternalPath(string name) { if (string.IsNullOrWhiteSpace(name) || name.Length > 1024 || Path.IsPathRooted(name) || name.Contains('\\') || name.EndsWith('/') || name.Split('/').Any(segment => segment is "" or "." or "..")) throw new InvalidDataException($"Invalid internal package path '{name}'."); }
    private static string ScopeName(PluginDataScope scope) => scope switch { PluginDataScope.Block => "block", PluginDataScope.Inline => "inline", PluginDataScope.DocumentState => "state", _ => throw new ArgumentOutOfRangeException(nameof(scope)) };
    private static string PluginRequirementKey(string pluginId, string typeId, PluginDataScope scope) => $"{pluginId}:{typeId}:{ScopeName(scope)}";
    private static void ValidatePluginRequirements(LegacyPackageManifestV11 manifest, ProjectDocument document)
    {
        var declared = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in manifest.Plugins)
        {
            if (!PluginIdentifier(item.PluginId) || !PluginIdentifier(item.TypeId) || item.SchemaVersion < 1)
                throw new InvalidDataException("The v11 manifest contains an invalid plug-in requirement.");
            var key = PluginRequirementKey(item.PluginId, item.TypeId, ParseScope(item.Scope));
            if (!declared.TryAdd(key, item.SchemaVersion))
                throw new InvalidDataException($"Duplicate plug-in requirement '{key}'.");
        }
        var actual = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in DocumentPluginReferences.Collect(document))
        {
            var key = PluginRequirementKey(item.PluginId, item.TypeId, item.Scope);
            if (!actual.TryAdd(key, item.SchemaVersion) && actual[key] != item.SchemaVersion)
                throw new InvalidDataException($"Conflicting plug-in schema requirement '{key}'.");
        }
        if (declared.Count != actual.Count || actual.Any(pair => !declared.TryGetValue(pair.Key, out var version) || version != pair.Value)) throw new InvalidDataException("The plug-in inventory does not match the v11 document.");
    }
    private static PluginDataScope ParseScope(string scope) => scope switch
    {
        "block" => PluginDataScope.Block,
        "inline" => PluginDataScope.Inline,
        "state" => PluginDataScope.DocumentState,
        _ => throw new InvalidDataException($"Invalid plug-in scope '{scope}'.")
    };
    private static bool PluginIdentifier(string value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 160 && char.IsLetterOrDigit(value[0]) && value.All(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_');
    private static byte[] SerializeLimited<T>(T value, long maxBytes, string message) { using var memory = new MemoryStream(); using var writer = new SizeLimitedWriteStream(memory, maxBytes); try { JsonSerializer.Serialize(writer, value, JsonConfiguration.Create(indented: true)); return memory.ToArray(); } catch (SizeLimitExceededException) { throw new InvalidDataException(message); } }
    private static void DeleteArtifact(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ArtifactCleanupException(path, exception);
        }
    }

    private static void DeleteDirectoryArtifact(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ArtifactCleanupException(path, exception);
        }
    }
    private sealed class SizeLimitedWriteStream(Stream inner, long maxBytes) : Stream
    {
        private long _written;
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => _written; public override long Position { get => _written; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush(); public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken); public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { Ensure(count); inner.Write(buffer, offset, count); _written += count; }
        public override void Write(ReadOnlySpan<byte> buffer) { Ensure(buffer.Length); inner.Write(buffer); _written += buffer.Length; }
        private void Ensure(int count) { if (count < 0 || _written > maxBytes - count) throw new SizeLimitExceededException(); }
    }
    private sealed class SizeLimitExceededException : IOException;
}
