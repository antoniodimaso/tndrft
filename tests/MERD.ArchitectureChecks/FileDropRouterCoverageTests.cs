using MERD.Application.Abstractions;
using MERD.Extensibility;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Extensibility.Services;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class FileDropRouterCoverageTests
{
    [Fact]
    public async Task RouterMatchesCaseInsensitivelyAndReportsRecoverablePluginFailures()
    {
        var handled = new List<string>();
        var registry = new MerdPluginRegistry();
        registry.Register(
            new MerdPluginMetadata("test.drop", "Drop", "tests", new Version(1, 0)),
            MerdPluginOrigin.Native,
            "test",
            ["file-drop"],
            new Provider((path, _) =>
            {
                handled.Add(path);
                if (path.Contains("fail", StringComparison.Ordinal))
                    throw new IOException("expected");
                return ValueTask.CompletedTask;
            }));
        var errors = new RecordingErrors();
        var router = new MerdFileDropRouter(registry, errors);

        Assert.False(router.CanHandle("README"));
        Assert.False(await router.HandleAsync("file.txt"));
        Assert.True(router.CanHandle("image.DROP"));
        Assert.True(await router.HandleAsync("image.DROP"));
        Assert.True(await router.HandleAsync("fail.drop"));
        Assert.Equal(["image.DROP", "fail.drop"], handled);
        Assert.Single(errors.Exceptions);
    }

    private sealed class Provider(
        Func<string, CancellationToken, ValueTask> handle) : IMerdContributionProvider
    {
        public void RegisterContributions(IMerdPluginRegistry registry)
            => registry.AddFileDropHandler(new MerdFileDropContribution(
                "test.drop.handler", [".drop"], handle));
    }

    private sealed class RecordingErrors : IErrorHandler
    {
        public List<Exception> Exceptions { get; } = [];
        public string LogsDirectory => string.Empty;
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true)
            => Exceptions.Add(exception);
    }
}
