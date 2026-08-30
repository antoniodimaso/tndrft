using System.Collections.Immutable;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Infrastructure.Storage;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class V12PersistenceTests
{
    [Fact]
    public async Task FirstSaveUpgradesReadableV11ToV12()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "upgrade.merd");
            var repository = new ProjectPackageRepository();
            var original = CreateProject("v11 source");
            await repository.SaveV11CompatibilityAsync(path, original);

            var opened = await repository.LoadAsync(path);
            await repository.SaveAsync(path, opened);

            Assert.True(AppendOnlyProjectContainer.LooksLikeV12(path));
            var reopened = await repository.LoadAsync(path);
            Assert.Equal(original.Document.Id, reopened.Document.Id);
            Assert.Equal(original.Document.Title, reopened.Document.Title);
            Assert.Equal(original.Document.Nodes.Select(node => node.Id), reopened.Document.Nodes.Select(node => node.Id));
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task IncompleteAppendTailIsIgnoredAndNextSaveRecoversIt()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "tail.merd");
            var repository = new ProjectPackageRepository();
            var project = CreateProject("tail");
            await repository.SaveAsync(path, project);
            var validLength = new FileInfo(path).Length;
            await File.AppendAllBytesAsync(path, [1, 2, 3, 4, 5]);

            var recovered = await repository.LoadAsync(path);
            Assert.Equal(project.Document.Id, recovered.Document.Id);
            await repository.SaveAsync(path, recovered);
            Assert.True(new FileInfo(path).Length > validLength);
            Assert.Equal(project.Document.Id, (await repository.LoadAsync(path)).Document.Id);
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task ManualCompactionPreservesDocumentAndRemovesJournalHistory()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "compact.merd");
            var repository = new ProjectPackageRepository();
            var project = CreateProject("compact");
            await repository.SaveAsync(path, project);
            project = project with { Document = project.Document with { Title = "compact again" } };
            await repository.SaveAsync(path, project);
            var before = new FileInfo(path).Length;

            await ProjectPackageRepository.CompactAsync(path);

            var after = new FileInfo(path).Length;
            var reopened = await repository.LoadAsync(path);
            Assert.True(after <= before, $"Compaction grew package unexpectedly: before={before}, after={after}.");
            Assert.Equal(project.Document.Title, reopened.Document.Title);
        }
        finally { DeleteRoot(root); }
    }

    [Fact]
    public async Task UnchangedAssetsAreReusedAndRemainLazyAfterAppend()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "assets.merd");
            var repository = new ProjectPackageRepository();
            var asset = ProjectAsset.Create(Guid.NewGuid(), "asset.bin", "application/octet-stream", [1, 2, 3, 4]);
            var project = CreateProject("asset").AddAsset(asset);
            await repository.SaveAsync(path, project);
            var firstLength = new FileInfo(path).Length;

            var changed = project with { Document = project.Document with { Title = "asset changed" } };
            await repository.SaveAsync(path, changed);
            var secondLength = new FileInfo(path).Length;
            var loaded = await repository.LoadAsync(path);
            Assert.True(secondLength > firstLength);
            Assert.Null(loaded.Assets[asset.Id].Content.TryGetMemory());
            await using var stream = await loaded.Assets[asset.Id].Content.OpenReadAsync();
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, bytes.ToArray());
        }
        finally { DeleteRoot(root); }
    }

    private static DocumentProject CreateProject(string title)
    {
        var page = DocumentNode.PageNode("Page") with
        {
            Page = PageContent.Create([ParagraphBlock.FromText(title)])
        };
        return DocumentProject.Rehydrate(new ProjectDocument { Title = title, Nodes = [page] }, []);
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"merd-v12-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteRoot(string root)
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
    }
}
