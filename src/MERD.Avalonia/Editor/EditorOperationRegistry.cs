using System.Collections.Concurrent;
using MERD.Presentation.Abstractions;

namespace MERD.Avalonia.Editor;

/// <summary>Owns the lifecycle of request/response operations crossing the WebView boundary.</summary>
internal sealed class EditorOperationRegistry
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _snapshots = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<EditorAcknowledgement>> _acknowledgements = new();

    public (string RequestId, Task Completion) BeginSnapshot()
    {
        var requestId = Guid.NewGuid().ToString("N");
        var completion = NewCompletion<bool>();
        if (!_snapshots.TryAdd(requestId, completion))
            throw new InvalidOperationException("Could not create an editor snapshot request.");
        return (requestId, completion.Task);
    }

    public void CompleteSnapshot(string? requestId)
    {
        if (requestId is not null && _snapshots.TryRemove(requestId, out var completion))
            completion.TrySetResult(true);
    }

    public void FailSnapshot(string? requestId, Exception exception)
    {
        if (requestId is not null && _snapshots.TryRemove(requestId, out var completion))
            completion.TrySetException(exception);
    }

    public void RemoveSnapshot(string requestId) => _snapshots.TryRemove(requestId, out _);

    public Task<EditorAcknowledgement> BeginAcknowledgement(string messageId)
    {
        var completion = NewCompletion<EditorAcknowledgement>();
        if (!_acknowledgements.TryAdd(messageId, completion))
            throw new InvalidOperationException("Could not track an editor acknowledgement.");
        return completion.Task;
    }

    public bool TryGetAcknowledgement(
        string messageId,
        out TaskCompletionSource<EditorAcknowledgement> completion)
        => _acknowledgements.TryGetValue(messageId, out completion!);

    public void RemoveAcknowledgement(string messageId) => _acknowledgements.TryRemove(messageId, out _);

    public void FailSnapshots(Exception exception)
    {
        foreach (var completion in _snapshots.Values) completion.TrySetException(exception);
        _snapshots.Clear();
    }

    public void CancelAll()
    {
        foreach (var completion in _snapshots.Values) completion.TrySetCanceled();
        _snapshots.Clear();
        foreach (var completion in _acknowledgements.Values) completion.TrySetCanceled();
        _acknowledgements.Clear();
    }

    private static TaskCompletionSource<T> NewCompletion<T>()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
