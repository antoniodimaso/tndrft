using System.Security.Cryptography;
using MERD.Domain;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;
using MERD.Infrastructure.Storage;

namespace MERD.Infrastructure.Tests;

public sealed class PackageRoundTripTests
{
    [Fact]
    public async Task PackageRoundTripPreservesDocumentAndAssets()
    {
        var project = MerdProject.CreateNew("Round trip");
        var bytes = new byte[] { 1, 2, 3, 4, 5, 6 };
        var asset = new ProjectAsset
        {
            Id = Guid.NewGuid(),
            FileName = "test.png",
            MediaType = "image/png",
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            Data = bytes
        };
        project.Assets.Add(asset.Id, asset);
        project.Document.FindFirstPage()!.Page!.Blocks.Add(new ImageBlock { AssetId = asset.Id });

        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".merd");
        try
        {
            var repository = new MerdPackageRepository();
            await repository.SaveAsync(path, project);
            var loaded = await repository.LoadAsync(path);

            Assert.Equal(project.Document.Title, loaded.Document.Title);
            Assert.True(loaded.Assets.TryGetValue(asset.Id, out var loadedAsset));
            Assert.Equal(bytes, loadedAsset!.Data);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Fact]
    public async Task InvalidZipIsRejected()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".merd");
        await File.WriteAllTextAsync(path, "not a zip");
        try
        {
            var repository = new MerdPackageRepository();
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
