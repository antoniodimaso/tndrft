using MERD.Application.Abstractions;
using MERD.Domain;

namespace MERD.Infrastructure.Storage;

/// <summary>
/// Serializes package publication while retaining only the newest pending
/// immutable snapshot. The working copy is never blocked by this queue.
/// </summary>
public sealed class MerdPackagePublisher(IProjectRepository repository) : IProjectPackagePublisher
{
    private readonly object _gate = new();
    private PendingRequest? _pending;
    private Task _worker = Task.CompletedTask;

    public event EventHandler<PackagePublicationStatusChangedEventArgs>? StatusChanged;

    public Task<ProjectSaveResult> PublishAsync(string path, MerdProject project, long revision, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        var request = new PendingRequest(path, project, revision);
        PendingRequest? superseded;
        lock (_gate)
        {
            superseded = _pending;
            _pending = request;
            if (_worker.IsCompleted) _worker = Task.Run(ProcessAsync, CancellationToken.None);
        }
        if (superseded is not null)
        {
            superseded.Completion.TrySetResult(new ProjectSaveResult(superseded.Project));
            RaiseStatus(PackagePublicationStatus.NotUpdated, superseded.Revision);
        }
        RaiseStatus(PackagePublicationStatus.Updating, revision);
        return request.Completion.Task.WaitAsync(cancellationToken);
    }

    public Task WaitForIdleAsync(CancellationToken cancellationToken = default)
        => _worker.WaitAsync(cancellationToken);

    private async Task ProcessAsync()
    {
        while (true)
        {
            PendingRequest? request;
            lock (_gate)
            {
                request = _pending;
                _pending = null;
            }
            if (request is null) return;
            try
            {
                var result = await repository.SaveAsync(request.Path, request.Project).ConfigureAwait(false);
                request.Completion.TrySetResult(result);
                RaiseStatus(PackagePublicationStatus.Updated, request.Revision);
            }
            catch (Exception exception)
            {
                request.Completion.TrySetException(exception);
                RaiseStatus(PackagePublicationStatus.Error, request.Revision, exception);
            }
        }
    }

    private void RaiseStatus(PackagePublicationStatus status, long revision, Exception? error = null)
        => StatusChanged?.Invoke(this, new PackagePublicationStatusChangedEventArgs(status, revision, error));

    private sealed class PendingRequest(string path, MerdProject project, long revision)
    {
        public string Path { get; } = path;
        public MerdProject Project { get; } = project;
        public long Revision { get; } = revision;
        public TaskCompletionSource<ProjectSaveResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
