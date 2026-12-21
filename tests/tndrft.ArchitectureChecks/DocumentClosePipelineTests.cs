using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Domain;
using tndrft.Presentation.Services;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class DocumentClosePipelineTests
{
    [Theory]
    [InlineData(UnsavedChangesChoice.Save, true, 1, 0)]
    [InlineData(UnsavedChangesChoice.Discard, true, 0, 1)]
    [InlineData(UnsavedChangesChoice.Cancel, false, 0, 0)]
    public async Task FlushesOnceAndHonorsTheCloseChoice(
        UnsavedChangesChoice choice,
        bool expectedClose,
        int expectedSaves,
        int expectedDeletes)
    {
        var session = new DocumentSession();
        await session.LoadDocumentAsync(DocumentProject.CreateNew(), null, isDirty: true);
        var state = new CountingStateCoordinator();
        var recovery = new CountingRecoveryService();
        var pipeline = new DocumentClosePipeline(session, state, new ChoiceMessageService(choice), recovery);
        var saves = 0;

        var close = await pipeline.PrepareAsync(_ =>
        {
            saves++;
            return Task.FromResult(true);
        });

        Assert.Equal(expectedClose, close);
        Assert.Equal(1, state.FlushCount);
        Assert.Equal(expectedSaves, saves);
        Assert.Equal(expectedDeletes, recovery.DeleteCount);
    }

    private sealed class CountingStateCoordinator : IDocumentStateCoordinator
    {
        public int FlushCount { get; private set; }
        public void Register(Func<CancellationToken, Task> flushParticipant) { }
        public Task FlushAsync(CancellationToken cancellationToken = default)
        {
            FlushCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class CountingRecoveryService : IDocumentRecoveryService
    {
        public int DeleteCount { get; private set; }
        public Task SaveAsync(DocumentProject project, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public Task<DocumentRecoverySnapshot?> GetLatestAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<DocumentRecoverySnapshot?>(null);
        public Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default)
        {
            DeleteCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class ChoiceMessageService(UnsavedChangesChoice choice) : IMessageService
    {
        public Task<UnsavedChangesChoice> AskSaveChangesAsync(
            string message = "Save changes before continuing?", string? title = null)
            => Task.FromResult(choice);
        public Task ShowInfoAsync(string message, string? title = null) => Task.CompletedTask;
        public Task ShowErrorAsync(string message, string? title = null) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message, string? title = null) => Task.FromResult(false);
        public Task<string?> PromptAsync(string message, string initialValue = "", string? title = null)
            => Task.FromResult<string?>(null);
        public Task<string?> PromptMultilineAsync(string message, string initialValue = "", string? title = null)
            => Task.FromResult<string?>(null);
    }
}
