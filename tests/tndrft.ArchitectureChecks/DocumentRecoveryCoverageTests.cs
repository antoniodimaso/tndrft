using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Infrastructure.Storage;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class DocumentRecoveryCoverageTests
{
    [Fact]
    public async Task LatestRecoverySkipsCorruptCandidatesAndHonorsCancellation()
    {
        var root = CreateRoot();
        try
        {
            var paths = new Paths(root);
            Directory.CreateDirectory(paths.RecoveryDirectory);
            var corrupt = Path.Combine(paths.RecoveryDirectory, $"{Guid.NewGuid():N}.autosave.tndrft");
            var valid = Path.Combine(paths.RecoveryDirectory, $"{Guid.NewGuid():N}.autosave.tndrft");
            await File.WriteAllTextAsync(corrupt, "corrupt");
            await File.WriteAllTextAsync(valid, "valid");
            File.SetLastWriteTimeUtc(valid, DateTime.UtcNow.AddMinutes(-1));
            File.SetLastWriteTimeUtc(corrupt, DateTime.UtcNow);
            var expected = DocumentProject.CreateNew("Recovered");
            var repository = new Repository(path =>
                path == corrupt ? throw new InvalidDataException("corrupt") : expected);
            var errors = new Errors();
            var service = new DocumentRecoveryService(repository, paths, errors);

            var snapshot = await service.GetLatestAsync();

            Assert.Equal("Recovered", snapshot!.Project.Document.Title);
            Assert.Single(errors.Exceptions);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.GetLatestAsync(cancellation.Token));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task SavePrunesExpiredSnapshotsButPreservesActiveAndDeleteRemovesBackup()
    {
        var root = CreateRoot();
        try
        {
            var paths = new Paths(root);
            Directory.CreateDirectory(paths.RecoveryDirectory);
            for (var index = 0; index < 52; index++)
            {
                var old = Path.Combine(paths.RecoveryDirectory, $"{Guid.NewGuid():N}.autosave.tndrft");
                await File.WriteAllTextAsync(old, "old");
                File.SetLastWriteTimeUtc(old, new DateTime(2020, 1, 1).AddMinutes(index));
            }
            var repository = new Repository(_ => DocumentProject.CreateNew());
            var service = new DocumentRecoveryService(
                repository, paths, clock: new Clock(new DateTimeOffset(2026, 8, 20, 0, 0, 0, TimeSpan.Zero)));
            var active = DocumentProject.CreateNew("Active");

            await service.SaveAsync(active);

            var activePath = Path.Combine(paths.RecoveryDirectory,
                $"{active.Document.Id:N}.autosave.tndrft");
            Assert.True(File.Exists(activePath));
            Assert.True(Directory.EnumerateFiles(paths.RecoveryDirectory, "*.autosave.tndrft").Count() <= 50);
            await File.WriteAllTextAsync(activePath + ".bak", "backup");
            await service.DeleteAsync(active.Document.Id);
            Assert.False(File.Exists(activePath));
            Assert.False(File.Exists(activePath + ".bak"));

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.DeleteAsync(Guid.NewGuid(), cancellation.Token));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"tndrft-recovery-coverage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private sealed class Repository(Func<string, DocumentProject> load) : IProjectRepository
    {
        public Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(load(path));

        public async Task<ProjectSaveResult> SaveAsync(
            string path, DocumentProject project, CancellationToken cancellationToken = default)
        {
            await File.WriteAllTextAsync(path, "recovery", cancellationToken);
            return new ProjectSaveResult(project);
        }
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

    private sealed class Errors : IErrorHandler
    {
        public List<Exception> Exceptions { get; } = [];
        public string LogsDirectory => string.Empty;
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true)
            => Exceptions.Add(exception);
    }

    private sealed class Clock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
