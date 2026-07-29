using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Documents;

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
            throw new FileNotFoundException("File MERD non trovato.", path);
        }

        if (info.Length > MaxPackageBytes)
        {
            throw new InvalidDataException("Il file MERD supera la dimensione massima consentita.");
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        if (archive.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException("Il pacchetto MERD contiene troppi elementi.");
        }

        var manifestEntry = archive.GetEntry(ManifestEntryName)
            ?? throw new InvalidDataException("Manifest MERD mancante.");
        if (manifestEntry.Length > 1024L * 1024L)
        {
            throw new InvalidDataException("Manifest MERD troppo grande.");
        }
        var manifest = await DeserializeEntryAsync<MerdManifest>(manifestEntry, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Manifest MERD non valido.");

        if (!string.Equals(manifest.Format, MerdDocument.FormatIdentifier, StringComparison.Ordinal) ||
            manifest.Version is < 1 or > MerdDocument.CurrentFormatVersion)
        {
            throw new InvalidDataException("Formato MERD non supportato.");
        }

        var documentEntry = GetSafeEntry(archive, manifest.DocumentEntry);
        if (documentEntry.Length > 128L * 1024L * 1024L)
        {
            throw new InvalidDataException("Documento MERD troppo grande.");
        }
        var document = await DeserializeEntryAsync<MerdDocument>(documentEntry, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Documento MERD non valido.");
        var project = new MerdProject { Document = document };

        foreach (var assetEntry in manifest.Assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (assetEntry.Length is < 0 or > 100L * 1024L * 1024L)
            {
                throw new InvalidDataException($"Asset non valido: {assetEntry.FileName}");
            }

            var entry = GetSafeEntry(archive, assetEntry.Entry);
            if (entry.Length != assetEntry.Length)
            {
                throw new InvalidDataException($"Lunghezza ZIP non valida per l'asset '{assetEntry.FileName}'.");
            }

            await using var assetStream = entry.Open();
            using var memory = new MemoryStream(capacity: checked((int)Math.Min(assetEntry.Length, int.MaxValue)));
            await CopyToLimitedAsync(assetStream, memory, assetEntry.Length, cancellationToken).ConfigureAwait(false);
            var data = memory.ToArray();
            if (data.LongLength != assetEntry.Length)
            {
                throw new InvalidDataException($"Lunghezza non valida per l'asset '{assetEntry.FileName}'.");
            }
            var hash = Convert.ToHexString(SHA256.HashData(data));
            if (!string.Equals(hash, assetEntry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Checksum non valido per l'asset '{assetEntry.FileName}'.");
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

        return project;
    }

    public async Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Percorso di salvataggio non valido.");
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
        var manifest = new MerdManifest
        {
            Format = MerdDocument.FormatIdentifier,
            Version = MerdDocument.CurrentFormatVersion,
            DocumentId = project.Document.Id,
            Title = project.Document.Title,
            SavedUtc = DateTimeOffset.UtcNow,
            OriginalPath = originalPath
        };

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
                asset.Sha256 = hash;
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
                throw new InvalidDataException("Asset compresso oltre la dimensione dichiarata.");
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
        if (string.IsNullOrWhiteSpace(name) || name.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(name))
        {
            throw new InvalidDataException("Percorso interno al pacchetto non valido.");
        }

        return archive.GetEntry(name) ?? throw new InvalidDataException($"Elemento mancante nel pacchetto: {name}");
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
