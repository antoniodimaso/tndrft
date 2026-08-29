using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Infrastructure.Storage;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class V11PublishingTests
{
    [Fact]
    public async Task PublisherProcessesTheNewestPendingRevisionAfterTheCurrentPackage()
    {
        var repository = new BlockingRepository();
        var publisher = new MerdPackagePublisher(repository);
        var first = publisher.PublishAsync("first.merd", MerdProject.CreateNew("first"), 1);

        await repository.FirstStarted.Task;
        var second = publisher.PublishAsync("second.merd", MerdProject.CreateNew("second"), 2);
        repository.Release.TrySetResult(true);

        await Task.WhenAll(first, second);
        await publisher.WaitForIdleAsync();

        Assert.Equal(["first.merd", "second.merd"], repository.Paths);
    }

    [Fact]
    public async Task PublisherDoesNotRepublishAnAlreadyPublishedRevision()
    {
        var repository = new CountingRepository();
        var publisher = new MerdPackagePublisher(repository);
        await publisher.PublishAsync("same.merd", MerdProject.CreateNew("same"), 7);
        await publisher.WaitForIdleAsync();
        await publisher.PublishAsync("same.merd", MerdProject.CreateNew("same"), 7);

        Assert.Equal(1, repository.SaveCount);
    }

    private sealed class BlockingRepository : IProjectRepository
    {
        public TaskCompletionSource<bool> FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Paths { get; } = [];

        public Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async Task<ProjectSaveResult> SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
        {
            var isFirst = false;
            lock (Paths)
            {
                isFirst = Paths.Count == 0;
                Paths.Add(path);
            }

            if (isFirst)
            {
                FirstStarted.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return new ProjectSaveResult(project);
        }
    }

    private sealed class CountingRepository : IProjectRepository
    {
        public int SaveCount { get; private set; }

        public Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ProjectSaveResult> SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return Task.FromResult(new ProjectSaveResult(project));
        }
    }
}
