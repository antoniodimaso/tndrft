using tndrft.Application.Abstractions;
using tndrft.Avalonia.Services;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class ApplicationErrorHandlerTests
{
    [Fact]
    public void OperationalFailureIsReportedAndConvertedAtTheUiBoundary()
    {
        var log = new RecordingDiagnosticLog();
        var handler = new ApplicationErrorHandler(new NoOpMessageService(), log);

        handler.Run("read settings", () => throw new IOException("disk unavailable"), notifyUser: false);

        Assert.Single(log.Entries);
        Assert.IsType<IOException>(log.Entries[0].Exception);
    }

    [Theory]
    [MemberData(nameof(ProgrammingFailures))]
    public void ProgrammingFailureIsReportedAndRethrown(Exception failure)
    {
        var log = new RecordingDiagnosticLog();
        var handler = new ApplicationErrorHandler(new NoOpMessageService(), log);

        var thrown = Assert.Throws(failure.GetType(),
            () => handler.Run("update state", () => throw failure, notifyUser: false));

        Assert.Same(failure, thrown);
        Assert.Single(log.Entries);
    }

    [Fact]
    public async Task CancellationIsNeverConvertedIntoAUiError()
    {
        var log = new RecordingDiagnosticLog();
        var handler = new ApplicationErrorHandler(new NoOpMessageService(), log);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handler.RunAsync("cancel work", () => Task.FromCanceled(new CancellationToken(true)), notifyUser: false));

        Assert.Empty(log.Entries);
    }

    [Fact]
    public void OnlyOperationalUnhandledFailuresPermitContinuation()
    {
        Assert.True(ExceptionPolicy.CanContinueAfterUnhandled(new IOException("disk unavailable")));
        Assert.True(ExceptionPolicy.CanContinueAfterUnhandled(new InvalidDataException("invalid external data")));
        Assert.True(ExceptionPolicy.CanContinueAfterUnhandled(new TimeoutException("slow operation")));
        Assert.False(ExceptionPolicy.CanContinueAfterUnhandled(new ArgumentException("bad contract")));
        Assert.False(ExceptionPolicy.CanContinueAfterUnhandled(new InvalidOperationException("broken state")));
        Assert.False(ExceptionPolicy.CanContinueAfterUnhandled(new ObjectDisposedException("service")));
    }

    public static TheoryData<Exception> ProgrammingFailures => new()
    {
        new ArgumentException("bad contract"),
        new InvalidOperationException("broken state"),
        new ObjectDisposedException("service")
    };

    private sealed class RecordingDiagnosticLog : IDiagnosticLog
    {
        public string LogsDirectory => "logs";
        public List<(Exception Exception, string Operation)> Entries { get; } = [];
        public void Write(Exception exception, string operation) => Entries.Add((exception, operation));
    }

    private sealed class NoOpMessageService : IMessageService
    {
        public Task ShowInfoAsync(string message, string? title = null) => Task.CompletedTask;
        public Task ShowErrorAsync(string message, string? title = null) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message, string? title = null) => Task.FromResult(false);
        public Task<UnsavedChangesChoice> AskSaveChangesAsync(string message = "Save changes before continuing?", string? title = null)
            => Task.FromResult(UnsavedChangesChoice.Cancel);
        public Task<string?> PromptAsync(string message, string initialValue = "", string? title = null)
            => Task.FromResult<string?>(null);
        public Task<string?> PromptMultilineAsync(string message, string initialValue = "", string? title = null)
            => Task.FromResult<string?>(null);
    }
}
