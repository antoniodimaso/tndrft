using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Loading;
using tndrft.Plugin.SDK;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class PluginManifestCoverageTests
{
    [Fact]
    public void ValidManifestNormalizesVersionsOriginsAndContainedPaths()
    {
        var root = CreateRoot();
        try
        {
            var manifest = Valid();
            manifest.EditorExtensions =
            [
                new ProjectPackageManifestEditorExtension
                {
                    Id = "test.editor",
                    Script = Path.Combine("web", "editor.js"),
                    Style = Path.Combine("web", "editor.css")
                }
            ];

            manifest.Validate(root, PluginOrigin.External);

            Assert.Equal(PluginOrigin.External, manifest.ParsedOrigin);
            Assert.Equal(new Version(2, 0, 0), manifest.Metadata.Version);
            Assert.True(manifest.IsCompatibleWithHost(new Version(2, 0)));
            Assert.False(manifest.IsCompatibleWithHost(new Version(0, 7, 9)));
            Assert.StartsWith(Path.GetFullPath(root),
                PluginManifest.ResolveContainedPath(root, Path.Combine("lib", "plugin.dll")));

            manifest.Origin = " NATIVE ";
            Assert.Equal(PluginOrigin.Native, manifest.ParsedOrigin);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InvalidManifestFieldsFailAtTheirContractBoundary()
    {
        var root = CreateRoot();
        try
        {
            AssertInvalid(root, manifest => manifest.ManifestVersion = 1);
            AssertInvalid(root, manifest => manifest.Version = "not-a-version");
            AssertInvalid(root, manifest => manifest.MinimumHostVersion = "not-a-version");
            AssertInvalid(root, manifest => manifest.SdkMajorVersion = 5);
            AssertInvalid(root, manifest => manifest.Origin = "unknown");
            AssertInvalid(root, manifest => manifest.Origin = "native");
            AssertInvalid(root, manifest => manifest.EntryPoint.Assembly = string.Empty);
            AssertInvalid(root, manifest => manifest.EntryPoint.Type = string.Empty);
            AssertInvalid(root, manifest => manifest.EntryPoint.Assembly = Path.GetFullPath("outside.dll"));
            AssertInvalid(root, manifest => manifest.EntryPoint.Assembly = Path.Combine("..", "outside.dll"));
            AssertInvalid(root, manifest => manifest.Capabilities = []);
            AssertInvalid(root, manifest => manifest.Capabilities = ["bad capability"]);
            AssertInvalid(root, manifest => manifest.Capabilities = ["commands", "commands"]);
            AssertInvalid(root, manifest => manifest.EditorExtensions =
                [new ProjectPackageManifestEditorExtension { Id = "bad id", Script = "editor.js" }]);
            AssertInvalid(root, manifest => manifest.EditorExtensions =
                [new ProjectPackageManifestEditorExtension { Id = "test.editor", Script = Path.Combine("..", "editor.js") }]);
            AssertInvalid(root, manifest => manifest.EditorExtensions =
                [new ProjectPackageManifestEditorExtension
                {
                    Id = "test.editor", Script = "editor.js", Style = Path.Combine("..", "editor.css")
                }]);

            Assert.Throws<InvalidDataException>(() =>
                PluginManifest.ResolveContainedPath(root, string.Empty));
            Assert.Throws<InvalidDataException>(() =>
                PluginManifest.ResolveContainedPath(root, Path.GetFullPath("rooted.dll")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void NullManifestCollectionsAreNormalizedBeforeValidation()
    {
        var root = CreateRoot();
        try
        {
            var manifest = Valid();
            manifest.EntryPoint = null!;
            manifest.Capabilities = null!;
            manifest.EditorExtensions = null!;

            Assert.Throws<InvalidDataException>(() =>
                manifest.Validate(root, PluginOrigin.External));
            Assert.NotNull(manifest.EntryPoint);
            Assert.NotNull(manifest.Capabilities);
            Assert.NotNull(manifest.EditorExtensions);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void AssertInvalid(string root, Action<PluginManifest> mutate)
    {
        var manifest = Valid();
        mutate(manifest);
        Assert.Throws<InvalidDataException>(() =>
            manifest.Validate(root, PluginOrigin.External));
    }

    private static PluginManifest Valid() => new()
    {
        Id = "test.plugin",
        Name = "Test plugin",
        Author = "architecture-checks",
        Version = "2.0.0-preview.1",
        ManifestVersion = PluginManifest.CurrentManifestVersion,
        SdkMajorVersion = PluginSdkContract.MajorVersion,
        MinimumHostVersion = "0.8.0",
        Origin = "external",
        EntryPoint = new ProjectPackageManifestEntryPoint
        {
            Assembly = Path.Combine("lib", "plugin.dll"),
            Type = "Test.Plugin"
        },
        Capabilities = ["commands"]
    };

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"tndrft-manifest-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}
