using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using tndrft.Domain;
using tndrft.Domain.Assets;
using tndrft.Domain.Documents;

namespace tndrft.Infrastructure.Storage;

/// <summary>
/// Low-level append-only Typendraft container. It deliberately knows nothing about
/// the application session or plug-in registry; it only stores validated
/// immutable records and the latest commit index.
/// </summary>
internal static class AppendOnlyProjectContainer
{
    private static readonly JsonSerializerOptions Json = JsonConfiguration.Create(indented: false);
    private const byte BrotliCompression = 1;
    private const int BufferSize = 64 * 1024;

    public static bool HasPackageHeader(string path)
    {
        if (!File.Exists(path)) return false;
        Span<byte> magic = stackalloc byte[PersistenceFormat.HeaderMagic.Length];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
        return stream.Read(magic) == magic.Length
            && magic.SequenceEqual(Encoding.ASCII.GetBytes(PersistenceFormat.HeaderMagic));
    }

    public static async Task<DocumentProject> LoadAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            BufferSize, FileOptions.Asynchronous | FileOptions.RandomAccess);
        var state = await ReadStateAsync(stream, cancellationToken).ConfigureAwait(false);
        var metadataBytes = await ReadRecordPayloadAsync(stream, state.Index.Metadata, cancellationToken).ConfigureAwait(false);
        var metadata = Deserialize<AppendOnlyProjectMetadata>(metadataBytes, "Typendraft metadata");
        ValidateMetadata(metadata, state.Index.DocumentId);

        var pages = new Dictionary<Guid, PersistencePage>();
        foreach (var node in Flatten(metadata.Nodes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!node.PageContentId.HasValue) continue;
            if (!state.Index.Pages.TryGetValue(node.Id, out var reference))
                throw new InvalidDataException($"The Typendraft package is missing page chunk '{node.Id:D}'.");
            var page = Deserialize<AppendOnlyPageChunk>(
                await ReadRecordPayloadAsync(stream, reference, cancellationToken).ConfigureAwait(false),
                "Typendraft page chunk");
            if (page.NodeId != node.Id || page.Page.Id != node.PageContentId.Value)
                throw new InvalidDataException("A Typendraft page chunk does not match its metadata index.");
            pages[node.Id] = page.Page;
        }

        var persistence = new PersistenceProject
        {
            Id = metadata.DocumentId,
            Title = metadata.Title,
            CreatedUtc = metadata.CreatedUtc,
            ModifiedUtc = metadata.ModifiedUtc,
            Settings = metadata.Settings,
            PluginStates = metadata.PluginStates,
            PluginQuarantine = metadata.PluginQuarantine,
            LastActivePageNodeId = metadata.LastActivePageNodeId,
            Nodes = metadata.Nodes.Select(node => ToPersistenceNode(node, pages)).ToList(),
            ExtensionData = metadata.ExtensionData
        };

        var assets = metadata.Assets.Select(asset =>
        {
            if (!state.Index.Assets.TryGetValue(asset.Sha256, out var reference))
                throw new InvalidDataException($"The Typendraft package is missing asset '{asset.Sha256}'.");
            if (reference.Type != AppendOnlyRecordType.Asset || reference.UncompressedLength != asset.Length)
                throw new InvalidDataException($"The Typendraft asset declaration for '{asset.Sha256}' is invalid.");
            return ProjectAsset.FromContent(
                asset.Id,
                asset.FileName,
                asset.MediaType,
                new AppendOnlyAssetContent(path, reference, new ContentHash(asset.Sha256)));
        }).ToImmutableArray();

        var project = DocumentProject.Rehydrate(PersistenceProjectMapper.ToDomain(persistence), assets);
        if (project.Document.Id != state.Index.DocumentId)
            throw new InvalidDataException("The Typendraft package document identifier changed during validation.");
        ValidatePluginInventory(metadata.Plugins, project.Document);
        return project;
    }

    public static async Task<DocumentProject> RebindAssetsAsync(
        string path,
        DocumentProject project,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            BufferSize, FileOptions.Asynchronous | FileOptions.RandomAccess);
        var state = await ReadStateAsync(stream, cancellationToken).ConfigureAwait(false);
        return project.WithAssets(project.Assets.ToImmutableDictionary(
            pair => pair.Key,
            pair =>
            {
                if (!state.Index.Assets.TryGetValue(pair.Value.Sha256.ToLowerInvariant(), out var reference))
                    throw new InvalidDataException($"The Typendraft package is missing asset '{pair.Value.Sha256}'.");
                return ProjectAsset.FromContent(
                    pair.Value.Id,
                    pair.Value.FileName,
                    pair.Value.MediaType,
                    new AppendOnlyAssetContent(path, reference, pair.Value.Hash));
            }));
    }

    public static async Task SaveAsync(
        string path,
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        if (File.Exists(fullPath))
        {
            await AppendAsync(fullPath, project, revision, cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            BufferSize, FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.WriteThrough);
        await WriteHeaderAsync(stream, project.Document.Id, cancellationToken).ConfigureAwait(false);
        await AppendCommitAsync(stream, null, project, revision, cancellationToken).ConfigureAwait(false);
    }

    public static async Task AppendAsync(
        string path,
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        await using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            BufferSize, FileOptions.Asynchronous | FileOptions.RandomAccess);
        var state = await ReadStateAsync(read, cancellationToken).ConfigureAwait(false);
        if (state.Index.DocumentId != project.Document.Id)
            throw new InvalidDataException("The Typendraft package belongs to another document.");
        await read.DisposeAsync().ConfigureAwait(false);

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None,
            BufferSize, FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.WriteThrough);
        stream.SetLength(state.ValidEndOffset);
        stream.Position = state.ValidEndOffset;
        try
        {
            await AppendCommitAsync(stream, state, project, Math.Max(revision, state.Index.Revision + 1), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            stream.SetLength(state.ValidEndOffset);
            stream.Position = state.ValidEndOffset;
            await stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    public static async Task CompactAsync(
        string temporaryPath,
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken = default)
    {
        DeleteArtifact(temporaryPath);
        await SaveAsync(temporaryPath, project, revision, cancellationToken).ConfigureAwait(false);
        await ValidateAsync(temporaryPath, project, cancellationToken).ConfigureAwait(false);
    }

    public static async Task ValidateAsync(string path, DocumentProject expected, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(path, cancellationToken).ConfigureAwait(false);
        if (loaded.Document.Id != expected.Document.Id)
            throw new InvalidDataException("The Typendraft package validation changed the document identifier.");
        var expectedJson = Serialize(PersistenceProjectMapper.FromDomain(expected.Document));
        var actualJson = Serialize(PersistenceProjectMapper.FromDomain(loaded.Document));
        if (!expectedJson.AsSpan().SequenceEqual(actualJson))
            throw new InvalidDataException("The Typendraft package validation changed the document content.");
    }

    public static async ValueTask<bool> NeedsCompactionAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return false;
        var length = new FileInfo(path).Length;
        if (length >= PersistenceFormat.CompactionByteThreshold) return true;
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.RandomAccess);
        var state = await ReadStateAsync(stream, cancellationToken).ConfigureAwait(false);
        var live = state.Index.Metadata.TotalLength
            + state.Index.Pages.Values.Sum(reference => reference.TotalLength)
            + state.Index.Assets.Values.Sum(reference => reference.TotalLength)
            + PersistenceFormat.FooterSize;
        return live > 0 && length > live * 2;
    }

    private static async Task AppendCommitAsync(
        FileStream stream,
        PackageState? previous,
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken)
    {
        var persistence = PersistenceProjectMapper.FromDomain(project.Document);
        var metadata = CreateMetadata(project, persistence);
        var metadataBytes = Serialize(metadata);
        var references = previous?.Records ?? new Dictionary<string, AppendOnlyRecordReference>(StringComparer.OrdinalIgnoreCase);
        var metadataReference = await AppendOrReuseAsync(stream, references, AppendOnlyRecordType.Metadata, metadataBytes, revision, cancellationToken).ConfigureAwait(false);
        var pageReferences = new Dictionary<Guid, AppendOnlyRecordReference>();
        foreach (var node in Flatten(metadata.Nodes))
        {
            if (!node.PageContentId.HasValue) continue;
            var page = FindPersistencePage(persistence.Nodes, node.Id);
            if (page is null) throw new InvalidDataException($"Missing page content for node '{node.Id:D}'.");
            var chunk = new AppendOnlyPageChunk { NodeId = node.Id, Page = page };
            pageReferences[node.Id] = await AppendOrReuseAsync(
                stream, references, AppendOnlyRecordType.Page, Serialize(chunk), revision, cancellationToken).ConfigureAwait(false);
        }

        var assetReferences = new Dictionary<string, AppendOnlyRecordReference>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in project.Assets.Values.GroupBy(value => value.Sha256, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).OrderBy(value => value.Sha256, StringComparer.OrdinalIgnoreCase))
        {
            if (!references.TryGetValue(asset.Sha256, out var assetReference))
            {
                await using var source = await asset.Content.OpenReadAsync(cancellationToken).ConfigureAwait(false);
                var bytes = await ReadLimitedAsync(source, asset.Length, cancellationToken).ConfigureAwait(false);
                ValidateHash(bytes, asset.Sha256, asset.FileName);
                assetReference = await AppendOrReuseAsync(stream, references, AppendOnlyRecordType.Asset, bytes, revision, cancellationToken).ConfigureAwait(false);
            }
            assetReferences[asset.Sha256.ToLowerInvariant()] = assetReference;
        }

        var index = new AppendOnlyCommitIndex
        {
            DocumentId = project.Document.Id,
            Revision = revision,
            Metadata = metadataReference,
            Pages = pageReferences,
            Assets = assetReferences
        };
        var indexBytes = Serialize(index);
        var indexReference = await AppendRecordAsync(stream, AppendOnlyRecordType.CommitIndex, indexBytes, revision, cancellationToken).ConfigureAwait(false);
        await AppendFooterAsync(stream, indexReference, revision, indexBytes, cancellationToken).ConfigureAwait(false);
        if (stream.Length > PersistenceFormat.MaxPackageBytes)
            throw new InvalidDataException("The Typendraft package exceeds the 512 MiB physical limit.");
    }

    private static AppendOnlyProjectMetadata CreateMetadata(DocumentProject project, PersistenceProject persistence)
        => new()
        {
            DocumentId = persistence.Id,
            Title = persistence.Title,
            CreatedUtc = persistence.CreatedUtc,
            ModifiedUtc = persistence.ModifiedUtc,
            Settings = persistence.Settings,
            PluginStates = persistence.PluginStates,
            PluginQuarantine = persistence.PluginQuarantine,
            LastActivePageNodeId = persistence.LastActivePageNodeId,
            Nodes = persistence.Nodes.Select(ToMetadataNode).ToList(),
            Assets = project.Assets.Values.OrderBy(value => value.Id).Select(value => new AppendOnlyAssetEntry
            {
                Id = value.Id, FileName = Path.GetFileName(value.FileName), MediaType = value.MediaType,
                Sha256 = value.Sha256.ToLowerInvariant(), Length = value.Length
            }).ToList(),
            Plugins = DocumentPluginReferences.Collect(project.Document).GroupBy(
                    value => (value.PluginId, value.TypeId, value.Scope))
                .Select(group => group.OrderBy(value => value.SchemaVersion).First())
                .OrderBy(value => value.PluginId, StringComparer.Ordinal)
                .ThenBy(value => value.TypeId, StringComparer.Ordinal)
                .Select(value => new PackagePluginRequirement
                {
                    PluginId = value.PluginId, TypeId = value.TypeId, SchemaVersion = value.SchemaVersion,
                    Scope = value.Scope switch
                    {
                        PluginDataScope.Block => "block",
                        PluginDataScope.Inline => "inline",
                        PluginDataScope.DocumentState => "state",
                        _ => throw new InvalidDataException("Unknown plug-in data scope.")
                    }
                }).ToList(),
            ExtensionData = persistence.ExtensionData
        };

    private static AppendOnlyNodeMetadata ToMetadataNode(PersistenceNode node)
        => new()
        {
            Id = node.Id,
            Kind = node.Kind,
            Title = node.Title,
            PageContentId = node.Page?.Id,
            Children = node.Children.Select(ToMetadataNode).ToList(),
            ExtensionData = node.ExtensionData
        };

    private static PersistenceNode ToPersistenceNode(AppendOnlyNodeMetadata node, IReadOnlyDictionary<Guid, PersistencePage> pages)
        => new()
        {
            Id = node.Id,
            Kind = node.Kind,
            Title = node.Title,
            Children = node.Children.Select(child => ToPersistenceNode(child, pages)).ToList(),
            Page = node.PageContentId is { } pageId && pages.TryGetValue(node.Id, out var page) ? page : null,
            ExtensionData = node.ExtensionData
        };

    private static PersistencePage? FindPersistencePage(IEnumerable<PersistenceNode> nodes, Guid nodeId)
    {
        foreach (var node in nodes)
        {
            if (node.Id == nodeId) return node.Page;
            var found = FindPersistencePage(node.Children, nodeId);
            if (found is not null) return found;
        }
        return null;
    }

    private static IEnumerable<AppendOnlyNodeMetadata> Flatten(IEnumerable<AppendOnlyNodeMetadata> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Flatten(node.Children)) yield return child;
        }
    }

    private static async Task<AppendOnlyRecordReference> AppendOrReuseAsync(
        FileStream stream,
        Dictionary<string, AppendOnlyRecordReference> records,
        AppendOnlyRecordType type,
        byte[] payload,
        long revision,
        CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        if (records.TryGetValue(hash, out var existing) && existing.Type == type)
            return existing;
        var reference = await AppendRecordAsync(stream, type, payload, revision, cancellationToken).ConfigureAwait(false);
        records[hash] = reference;
        return reference;
    }

    private static async Task<AppendOnlyRecordReference> AppendRecordAsync(
        FileStream stream,
        AppendOnlyRecordType type,
        byte[] payload,
        long revision,
        CancellationToken cancellationToken)
    {
        if (payload.LongLength > PersistenceFormat.MaxRecordBytes)
            throw new InvalidDataException("A Typendraft record exceeds the maximum allowed size.");
        var compressed = Compress(payload);
        var hash = SHA256.HashData(payload);
        var checksum = BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(compressed).AsSpan(0, 4));
        var offset = stream.Position;
        var header = new byte[PersistenceFormat.RecordHeaderSize];
        header[0] = (byte)type;
        header[1] = BrotliCompression;
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(4), revision);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(12), payload.LongLength);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(20), compressed.LongLength);
        hash.CopyTo(header.AsSpan(28, 32));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(60), checksum);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(compressed, cancellationToken).ConfigureAwait(false);
        return new AppendOnlyRecordReference
        {
            Type = type,
            Offset = offset,
            TotalLength = header.LongLength + compressed.LongLength,
            Revision = revision,
            UncompressedLength = payload.LongLength,
            Sha256 = Convert.ToHexString(hash).ToLowerInvariant()
        };
    }

    private static async Task AppendFooterAsync(
        FileStream stream,
        AppendOnlyRecordReference index,
        long revision,
        byte[] indexPayload,
        CancellationToken cancellationToken)
    {
        var footer = new byte[PersistenceFormat.FooterSize];
        Encoding.ASCII.GetBytes(PersistenceFormat.FooterMagic).CopyTo(footer, 0);
        BinaryPrimitives.WriteInt64LittleEndian(footer.AsSpan(8), index.Offset);
        BinaryPrimitives.WriteInt64LittleEndian(footer.AsSpan(16), index.TotalLength);
        BinaryPrimitives.WriteInt64LittleEndian(footer.AsSpan(24), revision);
        SHA256.HashData(indexPayload).CopyTo(footer.AsSpan(32, 32));
        BinaryPrimitives.WriteUInt32LittleEndian(footer.AsSpan(64), BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(footer.AsSpan(0, 64)).AsSpan(0, 4)));
        await stream.WriteAsync(footer, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static async Task WriteHeaderAsync(FileStream stream, Guid documentId, CancellationToken cancellationToken)
    {
        var header = new byte[PersistenceFormat.HeaderSize];
        Encoding.ASCII.GetBytes(PersistenceFormat.HeaderMagic).CopyTo(header, 0);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), PersistenceFormat.Version);
        documentId.TryWriteBytes(header.AsSpan(16, 16));
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<PackageState> ReadStateAsync(FileStream stream, CancellationToken cancellationToken)
    {
        if (stream.Length < PersistenceFormat.HeaderSize)
            throw new InvalidDataException("Unsupported document format. The Typendraft document header is incomplete.");
        stream.Position = 0;
        var header = new byte[PersistenceFormat.HeaderSize];
        await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (!header.AsSpan(0, 8).SequenceEqual(Encoding.ASCII.GetBytes(PersistenceFormat.HeaderMagic)))
            throw new InvalidDataException("Unsupported document format. Open this file with the version that created it.");
        if (BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8)) != PersistenceFormat.Version)
            throw new InvalidDataException("Unsupported Typendraft document version.");
        var documentId = new Guid(header.AsSpan(16, 16));
        var records = new Dictionary<string, AppendOnlyRecordReference>(StringComparer.OrdinalIgnoreCase);
        AppendOnlyCommitIndex? latest = null;
        long validEnd = PersistenceFormat.HeaderSize;
        long position = validEnd;
        while (position < stream.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stream.Length - position >= PersistenceFormat.FooterSize)
            {
                stream.Position = position;
                var marker = new byte[8];
                await ReadExactlyAsync(stream, marker, cancellationToken).ConfigureAwait(false);
                if (marker.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(PersistenceFormat.FooterMagic)))
                {
                    var footer = new byte[PersistenceFormat.FooterSize];
                    marker.CopyTo(footer, 0);
                    await ReadExactlyAsync(stream, footer.AsMemory(8), cancellationToken).ConfigureAwait(false);
                    var expectedChecksum = BinaryPrimitives.ReadUInt32LittleEndian(footer.AsSpan(64));
                    var actualChecksum = BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(footer.AsSpan(0, 64)).AsSpan(0, 4));
                    if (expectedChecksum != actualChecksum) throw new InvalidDataException("A Typendraft commit footer checksum is invalid.");
                    var indexOffset = BinaryPrimitives.ReadInt64LittleEndian(footer.AsSpan(8));
                    var indexLength = BinaryPrimitives.ReadInt64LittleEndian(footer.AsSpan(16));
                    var revision = BinaryPrimitives.ReadInt64LittleEndian(footer.AsSpan(24));
                    if (indexOffset < PersistenceFormat.HeaderSize || indexLength <= PersistenceFormat.RecordHeaderSize
                        || indexOffset > stream.Length - indexLength)
                        throw new InvalidDataException("A Typendraft commit footer points outside the package.");
                    stream.Position = indexOffset;
                    var indexHeader = await ReadRecordHeaderAsync(stream, cancellationToken).ConfigureAwait(false);
                    if (indexHeader.Type != AppendOnlyRecordType.CommitIndex || indexHeader.TotalLength != indexLength)
                        throw new InvalidDataException("A Typendraft commit footer does not point to a commit index.");
                    var indexReference = ToReference(indexOffset, indexHeader);
                    var indexPayload = await ReadRecordPayloadAsync(stream, indexReference, cancellationToken).ConfigureAwait(false);
                    if (!SHA256.HashData(indexPayload).AsSpan().SequenceEqual(footer.AsSpan(32, 32)))
                        throw new InvalidDataException("A committed Typendraft index is corrupt.");
                    var candidate = Deserialize<AppendOnlyCommitIndex>(indexPayload, "Typendraft commit index");
                    ValidateIndex(candidate, documentId, revision);
                    latest = candidate;
                    validEnd = position + PersistenceFormat.FooterSize;
                    position = validEnd;
                    continue;
                }
            }

            stream.Position = position;
            RecordHeader record;
            try { record = await ReadRecordHeaderAsync(stream, cancellationToken).ConfigureAwait(false); }
            catch (EndOfStreamException) { break; }
            if (record.TotalLength <= PersistenceFormat.RecordHeaderSize || record.TotalLength > stream.Length - position)
                break;
            var reference = ToReference(position, record);
            records[reference.Sha256] = reference;
            position += reference.TotalLength;
        }
        if (latest is null) throw new InvalidDataException("The Typendraft package contains no valid commit.");
        foreach (var reference in References(latest))
        {
            if (!records.TryGetValue(reference.Sha256, out var stored)
                || stored.Offset != reference.Offset
                || stored.TotalLength != reference.TotalLength)
                throw new InvalidDataException("The latest Typendraft commit references a missing record.");
        }
        return new PackageState(latest, records, validEnd);
    }

    private static IEnumerable<AppendOnlyRecordReference> References(AppendOnlyCommitIndex index)
    {
        yield return index.Metadata;
        foreach (var page in index.Pages.Values) yield return page;
        foreach (var asset in index.Assets.Values) yield return asset;
    }

    private static void ValidateIndex(AppendOnlyCommitIndex index, Guid documentId, long footerRevision)
    {
        if (index.DocumentId != documentId || index.Revision != footerRevision || index.Metadata.Type != AppendOnlyRecordType.Metadata
            || index.Metadata.Offset < PersistenceFormat.HeaderSize || index.Pages.Values.Any(reference => reference.Type != AppendOnlyRecordType.Page)
            || index.Assets.Values.Any(reference => reference.Type != AppendOnlyRecordType.Asset))
            throw new InvalidDataException("The Typendraft commit index is invalid.");
    }

    private static async Task<byte[]> ReadRecordPayloadAsync(FileStream stream, AppendOnlyRecordReference reference, CancellationToken cancellationToken)
    {
        stream.Position = reference.Offset;
        var header = await ReadRecordHeaderAsync(stream, cancellationToken).ConfigureAwait(false);
        if (header.TotalLength != reference.TotalLength || header.Type != reference.Type)
            throw new InvalidDataException("A Typendraft record reference no longer matches its record.");
        var compressed = new byte[checked((int)header.CompressedLength)];
        await ReadExactlyAsync(stream, compressed, cancellationToken).ConfigureAwait(false);
        var actualChecksum = BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(compressed).AsSpan(0, 4));
        if (actualChecksum != header.Checksum) throw new InvalidDataException("A Typendraft record checksum is invalid.");
        using var source = new MemoryStream(compressed, writable: false);
        using var decompressor = new BrotliStream(source, CompressionMode.Decompress);
        using var output = new MemoryStream(checked((int)header.UncompressedLength));
        await decompressor.CopyToAsync(output, BufferSize, cancellationToken).ConfigureAwait(false);
        var payload = output.ToArray();
        if (payload.LongLength != header.UncompressedLength || !SHA256.HashData(payload).AsSpan().SequenceEqual(header.Hash))
            throw new InvalidDataException("A Typendraft record failed length or SHA-256 validation.");
        return payload;
    }

    private static async Task<RecordHeader> ReadRecordHeaderAsync(FileStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[PersistenceFormat.RecordHeaderSize];
        await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false);
        var type = (AppendOnlyRecordType)header[0];
        if (!Enum.IsDefined(type) || header[1] != BrotliCompression || header[2] != 0 || header[3] != 0)
            throw new InvalidDataException("A Typendraft record header is invalid.");
        var uncompressed = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(12));
        var compressed = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(20));
        if (uncompressed < 0 || compressed < 0 || uncompressed > PersistenceFormat.MaxRecordBytes || compressed > PersistenceFormat.MaxRecordBytes)
            throw new InvalidDataException("A Typendraft record exceeds the safety limit.");
        return new RecordHeader(
            type,
            BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(4)),
            uncompressed,
            compressed,
            header.AsSpan(28, 32).ToArray(),
            BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(60)));
    }

    private static AppendOnlyRecordReference ToReference(long offset, RecordHeader header)
        => new()
        {
            Type = header.Type,
            Offset = offset,
            TotalLength = PersistenceFormat.RecordHeaderSize + header.CompressedLength,
            Revision = header.Revision,
            UncompressedLength = header.UncompressedLength,
            Sha256 = Convert.ToHexString(header.Hash).ToLowerInvariant()
        };

    private static async Task ReadExactlyAsync(FileStream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer[read..], cancellationToken).ConfigureAwait(false);
            if (count == 0) throw new EndOfStreamException();
            read += count;
        }
    }

    private static byte[] Compress(byte[] payload)
    {
        using var output = new MemoryStream();
        using (var compressor = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true))
            compressor.Write(payload);
        return output.ToArray();
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream source, long expectedLength, CancellationToken cancellationToken)
    {
        if (expectedLength is < 0 or > PersistenceFormat.MaxRecordBytes || expectedLength > int.MaxValue)
            throw new InvalidDataException("An asset exceeds the Typendraft record limit.");
        using var output = new MemoryStream(checked((int)expectedLength));
        await source.CopyToAsync(output, BufferSize, cancellationToken).ConfigureAwait(false);
        if (output.Length != expectedLength) throw new InvalidDataException("An asset has an inconsistent length.");
        return output.ToArray();
    }

    private static void ValidateHash(byte[] bytes, string expected, string label)
    {
        var actual = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Asset '{label}' failed SHA-256 validation.");
    }

    private static T Deserialize<T>(byte[] bytes, string label)
    {
        try { return JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new InvalidDataException($"Invalid {label}."); }
        catch (JsonException exception) { throw new InvalidDataException($"Invalid {label} JSON.", exception); }
    }

    private static byte[] Serialize<T>(T value)
    {
        var node = JsonSerializer.SerializeToNode(value, Json) ?? throw new InvalidDataException("Could not serialize Typendraft content.");
        return Encoding.UTF8.GetBytes(Canonicalize(node).ToJsonString(Json));
    }

    private static JsonNode Canonicalize(JsonNode node)
    {
        if (node is JsonObject objectNode)
        {
            var result = new JsonObject();
            foreach (var property in objectNode.OrderBy(property => property.Key, StringComparer.Ordinal))
                result[property.Key] = property.Value is null ? null : Canonicalize(property.Value);
            return result;
        }
        if (node is JsonArray arrayNode)
        {
            var result = new JsonArray();
            foreach (var item in arrayNode) result.Add(item is null ? null : Canonicalize(item));
            return result;
        }
        return node.DeepClone();
    }

    private static void ValidateMetadata(AppendOnlyProjectMetadata metadata, Guid documentId)
    {
        if (!string.Equals(metadata.Format, PersistenceFormat.Identifier, StringComparison.Ordinal)
            || metadata.Version != PersistenceFormat.Version || metadata.DocumentId != documentId
            || metadata.Assets.Count > Domain.Validation.DomainRules.MaxAssets)
            throw new InvalidDataException("The Typendraft metadata is invalid.");
        var ids = new HashSet<Guid>();
        foreach (var asset in metadata.Assets)
        {
            if (asset.Id == Guid.Empty || !ids.Add(asset.Id) || asset.Length < 0 || string.IsNullOrWhiteSpace(asset.FileName)
                || asset.FileName != Path.GetFileName(asset.FileName) || !ValidHash(asset.Sha256))
                throw new InvalidDataException("The Typendraft metadata contains an invalid asset.");
        }
    }

    private static void ValidatePluginInventory(
        IEnumerable<PackagePluginRequirement> declarations,
        ProjectDocument document)
    {
        var declared = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in declarations)
        {
            if (string.IsNullOrWhiteSpace(item.PluginId) || string.IsNullOrWhiteSpace(item.TypeId) || item.SchemaVersion < 1)
                throw new InvalidDataException("The Typendraft metadata contains an invalid plug-in requirement.");
            var key = $"{item.PluginId}:{item.TypeId}:{item.Scope}";
            if (!declared.TryAdd(key, item.SchemaVersion))
                throw new InvalidDataException($"Duplicate Typendraft plug-in requirement '{key}'.");
        }

        var actual = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in DocumentPluginReferences.Collect(document))
        {
            var scope = item.Scope switch
            {
                PluginDataScope.Block => "block",
                PluginDataScope.Inline => "inline",
                PluginDataScope.DocumentState => "state",
                _ => throw new InvalidDataException("Unknown plug-in data scope.")
            };
            var key = $"{item.PluginId}:{item.TypeId}:{scope}";
            if (!actual.TryAdd(key, item.SchemaVersion) && actual[key] != item.SchemaVersion)
                throw new InvalidDataException($"Conflicting Typendraft plug-in schema requirement '{key}'.");
        }
        if (declared.Count != actual.Count || actual.Any(pair => !declared.TryGetValue(pair.Key, out var version) || version != pair.Value))
            throw new InvalidDataException("The Typendraft plug-in inventory does not match the document.");
    }

    private static bool ValidHash(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);
    private static void DeleteArtifact(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ArtifactCleanupException(path, exception);
        }
    }

    private readonly record struct RecordHeader(
        AppendOnlyRecordType Type,
        long Revision,
        long UncompressedLength,
        long CompressedLength,
        byte[] Hash,
        uint Checksum)
    {
        public long TotalLength => PersistenceFormat.RecordHeaderSize + CompressedLength;
    }

    internal sealed record PackageState(
        AppendOnlyCommitIndex Index,
        Dictionary<string, AppendOnlyRecordReference> Records,
        long ValidEndOffset);
}

internal sealed class AppendOnlyAssetContent(
    string packagePath,
    AppendOnlyRecordReference reference,
    ContentHash hash) : IAssetContent
{
    public long Length => reference.UncompressedLength;
    public ContentHash Hash => hash;
    public ReadOnlyMemory<byte>? TryGetMemory() => null;

    public async ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
    {
        var file = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
        file.Position = reference.Offset;
        var header = new byte[PersistenceFormat.RecordHeaderSize];
        try
        {
            await file.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await file.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        var compressedLength = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(20));
        if (compressedLength < 0 || compressedLength > PersistenceFormat.MaxRecordBytes)
        {
            await file.DisposeAsync().ConfigureAwait(false);
            throw new InvalidDataException("A Typendraft asset record exceeds the safety limit.");
        }
        return new OwnedBrotliStream(new BrotliStream(new LimitedReadStream(file, compressedLength), CompressionMode.Decompress), file, reference.UncompressedLength);
    }

    private sealed class OwnedBrotliStream(Stream inner, FileStream owner, long length) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { inner.Dispose(); owner.Dispose(); }
            base.Dispose(disposing);
        }
        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            await owner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }

    private sealed class LimitedReadStream(Stream inner, long remaining) : Stream
    {
        private long _remaining = remaining;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _remaining;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (_remaining == 0) return 0;
            var read = inner.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
            _remaining -= read;
            return read;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_remaining == 0) return 0;
            var read = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _remaining)], cancellationToken).ConfigureAwait(false);
            _remaining -= read;
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
