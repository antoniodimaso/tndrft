using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace MERD.Infrastructure.Storage;

internal interface IZipRevisionStore
{
    Task<ZipRevisionIndex?> TryOpenLatestAsync(string path, CancellationToken cancellationToken = default);
    Task AppendAsync(string path, ZipRevisionWriteRequest request, CancellationToken cancellationToken = default);
    Task<byte[]> ReadEntryAsync(
        string path,
        ZipRevisionIndex index,
        string entryName,
        long maximumBytes,
        CancellationToken cancellationToken = default);
    ValueTask<Stream> OpenEntryAsync(
        string path,
        ZipRevisionIndex index,
        string entryName,
        long maximumBytes,
        CancellationToken cancellationToken = default);
    Task<IReadOnlySet<string>> ListEntriesAsync(
        string path,
        ZipRevisionIndex index,
        CancellationToken cancellationToken = default);
}

internal sealed record ZipRevisionEntrySource(
    string Name,
    Func<CancellationToken, ValueTask<Stream>> OpenReadAsync,
    CompressionLevel Compression = CompressionLevel.Optimal);

internal sealed record ZipRevisionWriteRequest(
    Guid RevisionId,
    IReadOnlyList<ZipRevisionEntrySource> Entries);

internal sealed record ZipRevisionSegment(
    Guid RevisionId,
    Guid? ParentRevisionId,
    long SegmentOffset,
    long SegmentLength,
    string SegmentSha256,
    long FooterOffset,
    int FooterLength);

internal sealed record ZipRevisionIndex(IReadOnlyList<ZipRevisionSegment> Segments)
{
    public ZipRevisionSegment Latest => Segments[0];
}

public sealed record ZipRevisionStorageOptions(
    int MaximumObsoleteRevisions = 128,
    double MaximumUnusedRatio = 0.25,
    long MinimumUnusedBytes = 16L * 1024L * 1024L)
{
    public static ZipRevisionStorageOptions Default { get; } = new();
}

internal sealed class OwnedZipEntryStream(Stream inner, ZipArchive owner) : Stream
{
    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override void Flush() => inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => inner.Read(buffer);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => inner.ReadAsync(buffer, cancellationToken);
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
            owner.Dispose();
        }
        base.Dispose(disposing);
    }
    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        owner.Dispose();
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Appends independent ZIP segments followed by a fixed trailer. A segment becomes
/// committed only when its trailer has been flushed, so incomplete tails are ignored.
/// </summary>
internal sealed class MerdZipRevisionStore : IZipRevisionStore
{
    private static readonly byte[] Magic = "MERDREV2"u8.ToArray();
    private const int TrailerLength = 44;
    private const int MaximumFooterBytes = 64 * 1024;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<ZipRevisionIndex?> TryOpenLatestAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return null;
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
        var latest = await FindLatestValidFooterAsync(stream, cancellationToken).ConfigureAwait(false);
        if (latest is null) return null;

        var segments = new List<ZipRevisionSegment>();
        var current = latest;
        var seen = new HashSet<long>();
        while (current is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!seen.Add(current.FooterOffset)) throw new InvalidDataException("The MERD revision chain contains a cycle.");
            if (!await ValidateSegmentAsync(stream, current, cancellationToken).ConfigureAwait(false))
                throw new InvalidDataException("The MERD revision chain contains a corrupt segment.");
            segments.Add(current.ToSegment());
            if (current.ParentFooterOffset is not { } parentOffset)
            {
                current = null;
                continue;
            }
            current = await ReadFooterAtAsync(stream, parentOffset, current.ParentFooterLength, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The MERD revision chain has an invalid parent footer.");
        }
        return new ZipRevisionIndex(segments);
    }

    public async Task AppendAsync(
        string path,
        ZipRevisionWriteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(request);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException("Invalid revision path.");
        Directory.CreateDirectory(directory);
        var temporarySegment = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.segment");
        try
        {
            await WriteSegmentAsync(temporarySegment, request.Entries, cancellationToken).ConfigureAwait(false);
            var segmentInfo = new FileInfo(temporarySegment);
            var segmentHash = await HashFileAsync(temporarySegment, cancellationToken).ConfigureAwait(false);
            var parentIndex = await TryOpenLatestAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var parent = parentIndex?.Latest;

            await using var destination = new FileStream(
                fullPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
            destination.Seek(0, SeekOrigin.End);
            var segmentOffset = destination.Position;
            await using (var source = new FileStream(
                             temporarySegment, FileMode.Open, FileAccess.Read, FileShare.Read,
                             64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await source.CopyToAsync(destination, 64 * 1024, cancellationToken).ConfigureAwait(false);
            }
            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);

            var footer = new RevisionFooter
            {
                LayoutVersion = 2,
                RevisionId = request.RevisionId,
                ParentRevisionId = parent?.RevisionId,
                ParentFooterOffset = parent?.FooterOffset,
                ParentFooterLength = parent?.FooterLength ?? 0,
                SegmentOffset = segmentOffset,
                SegmentLength = segmentInfo.Length,
                SegmentSha256 = segmentHash
            };
            var footerBytes = JsonSerializer.SerializeToUtf8Bytes(footer, _json);
            if (footerBytes.Length > MaximumFooterBytes) throw new InvalidDataException("The MERD revision footer is too large.");
            await destination.WriteAsync(footerBytes, cancellationToken).ConfigureAwait(false);
            Span<byte> footerLength = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(footerLength, footerBytes.Length);
            destination.Write(footerLength);
            await destination.WriteAsync(SHA256.HashData(footerBytes), cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync(Magic, cancellationToken).ConfigureAwait(false);
            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            destination.Flush(flushToDisk: true);
        }
        finally
        {
            if (File.Exists(temporarySegment)) File.Delete(temporarySegment);
        }
    }

    public async Task<byte[]> ReadEntryAsync(
        string path,
        ZipRevisionIndex index,
        string entryName,
        long maximumBytes,
        CancellationToken cancellationToken = default)
    {
        foreach (var segment in index.Segments)
        {
            await using var file = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
            using var bounded = new SegmentReadStream(file, segment.SegmentOffset, segment.SegmentLength);
            using var archive = new ZipArchive(bounded, ZipArchiveMode.Read, leaveOpen: false);
            var entry = archive.GetEntry(entryName);
            if (entry is null) continue;
            if (entry.Length < 0 || entry.Length > maximumBytes) throw new InvalidDataException($"Revision entry is too large: {entryName}");
            var bytes = GC.AllocateUninitializedArray<byte>(checked((int)entry.Length));
            await using var source = entry.Open();
            await source.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            return bytes;
        }
        throw new InvalidDataException($"Missing revision entry: {entryName}");
    }

    public ValueTask<Stream> OpenEntryAsync(
        string path,
        ZipRevisionIndex index,
        string entryName,
        long maximumBytes,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var segment in index.Segments)
        {
            var file = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
            SegmentReadStream? bounded = null;
            ZipArchive? archive = null;
            try
            {
                bounded = new SegmentReadStream(file, segment.SegmentOffset, segment.SegmentLength);
                archive = new ZipArchive(bounded, ZipArchiveMode.Read, leaveOpen: false);
                var entry = archive.GetEntry(entryName);
                if (entry is null)
                {
                    archive.Dispose();
                    archive = null;
                    bounded = null;
                    continue;
                }
                if (entry.Length < 0 || entry.Length > maximumBytes)
                    throw new InvalidDataException($"Revision entry is too large: {entryName}");
                return ValueTask.FromResult<Stream>(new OwnedZipEntryStream(entry.Open(), archive));
            }
            catch
            {
                archive?.Dispose();
                if (archive is null) bounded?.Dispose();
                file.Dispose();
                throw;
            }
        }
        throw new InvalidDataException($"Missing revision entry: {entryName}");
    }

    public async Task<IReadOnlySet<string>> ListEntriesAsync(
        string path,
        ZipRevisionIndex index,
        CancellationToken cancellationToken = default)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var segment in index.Segments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var file = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                64 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess);
            using var bounded = new SegmentReadStream(file, segment.SegmentOffset, segment.SegmentLength);
            using var archive = new ZipArchive(bounded, ZipArchiveMode.Read, leaveOpen: false);
            foreach (var entry in archive.Entries) names.Add(entry.FullName);
        }
        return names;
    }

    private async Task<FooterLocation?> FindLatestValidFooterAsync(
        FileStream stream,
        CancellationToken cancellationToken)
    {
        const int chunkSize = 64 * 1024;
        var buffer = new byte[chunkSize + Magic.Length - 1];
        var searchEnd = stream.Length;
        while (searchEnd >= TrailerLength)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = Math.Max(0, searchEnd - chunkSize);
            var count = checked((int)(searchEnd - start));
            stream.Position = start;
            await stream.ReadExactlyAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            for (var index = count - Magic.Length; index >= 0; index--)
            {
                if (!buffer.AsSpan(index, Magic.Length).SequenceEqual(Magic)) continue;
                var magicOffset = start + index;
                var footer = await TryReadFooterBeforeMagicAsync(stream, magicOffset, cancellationToken).ConfigureAwait(false);
                if (footer is not null && await ValidateSegmentAsync(stream, footer, cancellationToken).ConfigureAwait(false))
                    return footer;
            }
            if (start == 0) break;
            searchEnd = start + Magic.Length - 1;
        }
        return null;
    }

    private async Task<FooterLocation?> TryReadFooterBeforeMagicAsync(
        FileStream stream,
        long magicOffset,
        CancellationToken cancellationToken)
    {
        if (magicOffset < 36) return null;
        var lengthBytes = new byte[4];
        stream.Position = magicOffset - 36;
        await stream.ReadExactlyAsync(lengthBytes, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);
        if (length is <= 0 or > MaximumFooterBytes || magicOffset - 36 - length < 0) return null;
        return await ReadFooterAtAsync(stream, magicOffset - 36 - length, length, cancellationToken).ConfigureAwait(false);
    }

    private async Task<FooterLocation?> ReadFooterAtAsync(
        FileStream stream,
        long footerOffset,
        int footerLength,
        CancellationToken cancellationToken)
    {
        if (footerOffset < 0 || footerLength is <= 0 or > MaximumFooterBytes
            || footerOffset > stream.Length - footerLength - TrailerLength) return null;
        var bytes = new byte[footerLength];
        stream.Position = footerOffset;
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        var trailer = new byte[TrailerLength];
        await stream.ReadExactlyAsync(trailer, cancellationToken).ConfigureAwait(false);
        if (BinaryPrimitives.ReadInt32LittleEndian(trailer) != footerLength
            || !trailer.AsSpan(4, 32).SequenceEqual(SHA256.HashData(bytes))
            || !trailer.AsSpan(36, Magic.Length).SequenceEqual(Magic)) return null;
        RevisionFooter? footer;
        try { footer = JsonSerializer.Deserialize<RevisionFooter>(bytes, _json); }
        catch (JsonException) { return null; }
        if (footer is null || footer.LayoutVersion != 2 || footer.RevisionId == Guid.Empty
            || footer.SegmentOffset < 0 || footer.SegmentLength <= 0
            || footer.SegmentOffset + footer.SegmentLength != footerOffset
            || footer.SegmentSha256.Length != 64) return null;
        return new FooterLocation(footer, footerOffset, footerLength);
    }

    private static async Task<bool> ValidateSegmentAsync(
        FileStream stream,
        FooterLocation footer,
        CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        var remaining = footer.Footer.SegmentLength;
        stream.Position = footer.Footer.SegmentOffset;
        while (remaining > 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken).ConfigureAwait(false);
            if (read == 0) return false;
            hash.AppendData(buffer, 0, read);
            remaining -= read;
        }
        return string.Equals(Convert.ToHexString(hash.GetHashAndReset()), footer.Footer.SegmentSha256, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task WriteSegmentAsync(
        string path,
        IReadOnlyList<ZipRevisionEntrySource> entries,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!names.Add(source.Name)) throw new InvalidDataException($"Duplicate revision entry: {source.Name}");
                var entry = archive.CreateEntry(source.Name, source.Compression);
                await using var destination = entry.Open();
                await using var input = await source.OpenReadAsync(cancellationToken).ConfigureAwait(false);
                await input.CopyToAsync(destination, 64 * 1024, cancellationToken).ConfigureAwait(false);
            }
        }
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private sealed class RevisionFooter
    {
        public int LayoutVersion { get; set; }
        public Guid RevisionId { get; set; }
        public Guid? ParentRevisionId { get; set; }
        public long? ParentFooterOffset { get; set; }
        public int ParentFooterLength { get; set; }
        public long SegmentOffset { get; set; }
        public long SegmentLength { get; set; }
        public string SegmentSha256 { get; set; } = string.Empty;
    }

    private sealed record FooterLocation(RevisionFooter Footer, long FooterOffset, int FooterLength)
    {
        public long? ParentFooterOffset => Footer.ParentFooterOffset;
        public int ParentFooterLength => Footer.ParentFooterLength;
        public ZipRevisionSegment ToSegment() => new(
            Footer.RevisionId, Footer.ParentRevisionId, Footer.SegmentOffset, Footer.SegmentLength,
            Footer.SegmentSha256, FooterOffset, FooterLength);
    }

    private sealed class SegmentReadStream(Stream inner, long start, long length) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => Seek(value, SeekOrigin.Begin); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            inner.Position = start + _position;
            var read = inner.Read(buffer, offset, (int)Math.Min(count, length - _position));
            _position += read;
            return read;
        }
        public override int Read(Span<byte> buffer)
        {
            inner.Position = start + _position;
            var read = inner.Read(buffer[..(int)Math.Min(buffer.Length, length - _position)]);
            _position += read;
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (target < 0 || target > length) throw new IOException("Attempted to seek outside a ZIP revision segment.");
            return _position = target;
        }
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
