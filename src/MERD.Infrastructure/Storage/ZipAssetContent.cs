using System.IO.Compression;
using MERD.Domain.Assets;

namespace MERD.Infrastructure.Storage;

internal sealed class ZipAssetContent(
    string packagePath,
    string entryName,
    long length,
    ContentHash hash) : IAssetContent
{
    public long Length { get; } = length;
    public ContentHash Hash { get; } = hash;
    public ReadOnlyMemory<byte>? TryGetMemory() => null;

    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = new FileStream(
            packagePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: false);
            var entry = archive.GetEntry(entryName)
                ?? throw new InvalidDataException($"Missing MERD asset entry '{entryName}'.");
            return ValueTask.FromResult<Stream>(new OwnedZipEntryStream(entry.Open(), archive));
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private sealed class OwnedZipEntryStream(Stream inner, ZipArchive owner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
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
}
