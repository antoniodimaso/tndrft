using tndrft.Infrastructure.Storage;
using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Domain;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class AtomicDocumentExportPublisherTests
{
    [Fact]
    public async Task ExportBoundaryRejectsMissingDuplicateAndEscapedArtifacts()
    {
        var root = CreateRoot();
        try
        {
            var target = Path.Combine(root, "document.txt");
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new AtomicDocumentExportPublisher().PublishAsync(new MissingOutputExporter(), DocumentProject.CreateNew(), target));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new AtomicDocumentExportPublisher().PublishAsync(new DuplicateArtifactExporter(), DocumentProject.CreateNew(), target));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                new AtomicDocumentExportPublisher().PublishAsync(new EscapedArtifactExporter(), DocumentProject.CreateNew(), target));
            Assert.False(File.Exists(target));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task ExportBoundaryReportsOperationalCleanerFailureAfterCommit()
    {
        var root = CreateRoot();
        try
        {
            var target = Path.Combine(root, "document.txt");
            await Assert.ThrowsAsync<DocumentExportCleanupException>(() =>
                new AtomicDocumentExportPublisher().PublishAsync(
                    new FailingCleanerExporter(), DocumentProject.CreateNew(), target));
            Assert.Equal("committed", await File.ReadAllTextAsync(target));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class MissingOutputExporter : IDocumentExporter
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".txt"];
        public Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class DuplicateArtifactExporter : IDocumentExporter, IDocumentExportArtifactProvider
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".txt"];
        public async Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
            => await File.WriteAllTextAsync(path, "staged", cancellationToken);
        public IReadOnlyList<string> GetAuxiliaryDirectoryPaths(string documentPath)
        {
            var path = Path.Combine(Path.GetDirectoryName(documentPath)!, "assets");
            return [path, path];
        }
    }

    private sealed class EscapedArtifactExporter : IDocumentExporter, IDocumentExportArtifactProvider
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".txt"];
        public async Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
            => await File.WriteAllTextAsync(path, "staged", cancellationToken);
        public IReadOnlyList<string> GetAuxiliaryDirectoryPaths(string documentPath)
            => [Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(documentPath)!)!, "escaped")];
    }

    private sealed class FailingCleanerExporter :
        IDocumentExporter, IDocumentExportArtifactCleaner
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".txt"];
        public async Task ExportAsync(DocumentProject project, string path, CancellationToken cancellationToken = default)
            => await File.WriteAllTextAsync(path, "committed", cancellationToken);
        public void CleanupObsoleteArtifacts(string documentPath, IReadOnlyList<string> committedDirectoryPaths)
            => throw new IOException("cleanup failed");
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"tndrft-export-boundary-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}
