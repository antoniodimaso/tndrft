using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class ApplicationUtilityCoverageTests
{
    [Fact]
    public async Task OperationGateSerializesOperationsPropagatesCancellationAndRejectsUseAfterDispose()
    {
        using var gate = new DocumentOperationGate();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<int>();
        var first = gate.RunAsync(async _ =>
        {
            order.Add(1);
            firstEntered.SetResult();
            await releaseFirst.Task;
            order.Add(2);
            return 42;
        });
        await firstEntered.Task;
        var second = gate.RunAsync(_ =>
        {
            order.Add(3);
            return Task.CompletedTask;
        });
        Assert.Equal([1], order);
        releaseFirst.SetResult();

        Assert.Equal(42, await first);
        await second;
        Assert.Equal([1, 2, 3], order);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gate.RunAsync(_ => Task.FromResult(0), cancellation.Token));

        gate.Dispose();
        gate.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            gate.RunAsync(_ => Task.FromResult(0)));
    }

    [Fact]
    public void ResultsAndQueriesPreserveValuesErrorsAndMissingLookups()
    {
        var details = new OperationError(
            "test.failure", "Failure", "test", "architecture-checks",
            Severity: OperationErrorSeverity.Warning);
        Assert.True(OperationResult.Success().Succeeded);
        var failed = OperationResult.Failure("failed", details);
        Assert.False(failed.Succeeded);
        Assert.Same(details, failed.Details);
        var success = OperationResult.Success(42);
        Assert.True(success.Succeeded);
        Assert.Equal(42, success.Value);
        var genericFailure = OperationResult.Failure<int>("failed", details);
        Assert.False(genericFailure.Succeeded);
        Assert.Equal("failed", genericFailure.Error);

        var project = DocumentProject.CreateNew();
        var store = new DocumentStore(project);
        var queries = new DocumentQueries(store);
        var page = project.Document.FindFirstPage()!;
        Assert.Same(queries.Snapshot, queries.Snapshot);
        Assert.Equal(page.Id, queries.FindFirstPageId());
        Assert.Equal(page, queries.FindNode(page.Id));
        Assert.Null(queries.FindNode(Guid.NewGuid()));
        Assert.Equal(store.Index, queries.Index);

        var stackOverflow = (Exception)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(StackOverflowException));
        var accessViolation = (Exception)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(AccessViolationException));
        Assert.True(ExceptionPolicy.IsFatal(stackOverflow));
        Assert.True(ExceptionPolicy.IsFatal(accessViolation));
        Assert.True(ExceptionPolicy.IsOperational(new UnauthorizedAccessException()));
        Assert.True(ExceptionPolicy.IsOperational(new System.Security.SecurityException()));
    }

    [Fact]
    public void CommandDispatcherRejectsStaleAndInvalidResultsWithoutMutatingStore()
    {
        var store = new DocumentStore(DocumentProject.CreateNew("valid"));
        var dispatcher = new DocumentCommandDispatcher(store, new Clock());

        var stale = dispatcher.Execute(new InvalidResultCommand(), 1, out var staleChange);
        Assert.False(stale.Succeeded);
        Assert.Null(staleChange);
        Assert.Equal("document.revision-conflict", stale.Details!.Code);

        var invalid = dispatcher.Execute(new InvalidResultCommand(), 0, out var invalidChange);
        Assert.False(invalid.Succeeded);
        Assert.Null(invalidChange);
        Assert.Equal("document.invalid-command-result", invalid.Details!.Code);
        Assert.Equal("valid", store.Project.Document.Title);
    }

    private sealed class InvalidResultCommand : IDocumentCommand<bool>
    {
        public DocumentCommandResult<bool> Execute(DocumentProject project)
            => DocumentCommandResult.Success(
                project with { Document = project.Document with { Title = string.Empty } }, true);
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch;
    }
}
