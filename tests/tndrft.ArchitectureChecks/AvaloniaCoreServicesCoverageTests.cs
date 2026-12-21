using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;
using tndrft.UI.Contracts;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class AvaloniaCoreServicesCoverageTests
{
    [Fact]
    public async Task DocumentStateCoordinatorDeduplicatesSerializesAndDisposesParticipants()
    {
        using var coordinator = new DocumentStateCoordinator();
        var calls = 0;
        Func<CancellationToken, Task> participant = _ =>
        {
            calls++;
            return Task.CompletedTask;
        };
        coordinator.Register(participant);
        coordinator.Register(participant);
        await coordinator.FlushAsync();
        Assert.Equal(1, calls);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            coordinator.FlushAsync(cancellation.Token));

        coordinator.Dispose();
        coordinator.Dispose();
        Assert.Throws<ObjectDisposedException>(() => coordinator.Register(participant));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => coordinator.FlushAsync());
    }

    [Fact]
    public async Task OperationRegistryCompletesFailsRemovesAndCancelsIndependentOperations()
    {
        var registry = new EditorOperationRegistry();
        var (completedId, completed) = registry.BeginSnapshot();
        registry.CompleteSnapshot(null);
        registry.CompleteSnapshot("missing");
        registry.CompleteSnapshot(completedId);
        await completed;

        var (failedId, failed) = registry.BeginSnapshot();
        registry.FailSnapshot(null, new IOException());
        registry.FailSnapshot(failedId, new IOException("failed"));
        await Assert.ThrowsAsync<IOException>(() => failed);
        registry.RemoveSnapshot("missing");

        var acknowledged = registry.BeginAcknowledgement("message");
        Assert.True(registry.TryGetAcknowledgement("message", out var acknowledgement));
        Assert.False(registry.TryGetAcknowledgement("missing", out _));
        acknowledgement.SetResult(new EditorAcknowledgement("message", true));
        Assert.True((await acknowledged).Accepted);
        registry.RemoveAcknowledgement("message");

        var duplicate = registry.BeginAcknowledgement("duplicate");
        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = registry.BeginAcknowledgement("duplicate");
        });
        registry.RemoveAcknowledgement("duplicate");
        Assert.False(duplicate.IsCompleted);

        var (_, failedTogether) = registry.BeginSnapshot();
        registry.FailSnapshots(new InvalidDataException("all failed"));
        await Assert.ThrowsAsync<InvalidDataException>(() => failedTogether);

        var (_, cancelledSnapshot) = registry.BeginSnapshot();
        var cancelledAcknowledgement = registry.BeginAcknowledgement("cancelled");
        registry.CancelAll();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledSnapshot);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledAcknowledgement);
        registry.CancelAll();
    }

    [Fact]
    public void DiagnosticPathsAndPluginBoundaryPolicyExposeStableHostRules()
    {
        Assert.Throws<ArgumentException>(() => DiagnosticLogPaths.GetVersionDirectory(""));
        Assert.EndsWith(DiagnosticLogPaths.ApplicationVersion,
            DiagnosticLogPaths.GetVersionDirectory("logs"));
        var paths = new Paths(Path.Combine("root", "tndrft"));
        Assert.EndsWith(DiagnosticLogPaths.ApplicationVersion,
            DiagnosticLogPaths.GetVersionDirectory(paths.LogsDirectory));
        Assert.True(PluginBoundaryExceptionPolicy.IsIsolatedFailure(new IOException()));
        var fatal = (Exception)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(OutOfMemoryException));
        Assert.False(PluginBoundaryExceptionPolicy.IsIsolatedFailure(fatal));

        var insertion = new EditorPendingInsertion(
            new JsonObject { ["type"] = "paragraph" }, null,
            EditorInsertionPlacement.TopLevelAfterSelection, 3);
        Assert.Equal(3, insertion.Generation);
    }

    [Fact]
    public async Task EditorAssetLocatorBuildsDeterministicPluginRuntimeAndReusesCompletedCache()
    {
        var root = CreateRoot();
        try
        {
            var paths = new Paths(root);
            var clock = new Clock(new DateTimeOffset(2026, 8, 20, 0, 0, 0, TimeSpan.Zero));
            var locator = new EditorAssetLocator(paths, clock);
            var plain = await locator.GetEditorUriAsync(new EditorPluginAssets([], [], [], false));
            Assert.True(File.Exists(plain.LocalPath));

            var script = Path.Combine(root, "extension.js");
            var style = Path.Combine(root, "extension.css");
            File.WriteAllText(script, "window.extensionLoaded = true;");
            File.WriteAllText(style, ".extension { color: red; }");
            var assets = new EditorPluginAssets(
                ["zNode", "aNode", "zNode"],
                ["inlineNode", "aNode"],
                [new EditorExtensionAsset("test.plugin", "test extension", 10, script, style)],
                true);

            var first = await locator.GetEditorUriAsync(assets);
            var second = await locator.GetEditorUriAsync(assets);

            Assert.Equal(first, second);
            var html = File.ReadAllText(first.LocalPath);
            Assert.Contains("plugins/bootstrap.js", html);
            Assert.Contains("test.plugin.test_extension", html);
            var bootstrap = File.ReadAllText(Path.Combine(Path.GetDirectoryName(first.LocalPath)!, "plugins", "bootstrap.js"));
            Assert.Contains("aNode", bootstrap);
            Assert.Contains("inlineNode", bootstrap);

            var missing = assets with
            {
                Extensions = [new EditorExtensionAsset("test.plugin", "missing", 0,
                    Path.Combine(root, "missing.js"), null)]
            };
            await Assert.ThrowsAsync<FileNotFoundException>(() => locator.GetEditorUriAsync(missing));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"tndrft-avalonia-core-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private sealed class Paths(string root) : IAppPaths
    {
        public string ApplicationDataDirectory => root;
        public string LogsDirectory => Path.Combine(root, "logs");
        public string CacheDirectory => Path.Combine(root, "cache");
        public string PluginsDirectory => Path.Combine(root, "plugins");
        public string PluginSettingsPath => Path.Combine(root, "settings.json");
        public string RecoveryDirectory => Path.Combine(root, "recovery");
    }

    private sealed class Clock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
