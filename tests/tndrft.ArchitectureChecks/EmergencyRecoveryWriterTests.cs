using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Domain;
using tndrft.Domain.Documents;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;
using tndrft.Avalonia.Services;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class EmergencyRecoveryWriterTests
{
    [Fact]
    public async Task FlushesEditorBeforeCapturingRecovery()
    {
        var session = new DocumentSession();
        var recovery = new CapturingRecovery();
        var editor = new RecoveryEditor(async cancellationToken =>
        {
            await session.LoadDocumentAsync(
                DocumentProject.CreateNew("flushed editor"), null, isDirty: true, cancellationToken);
        });
        var errors = new RecordingErrors();
        var writer = new EmergencyRecoveryWriter(
            session, recovery, editor, errors, TimeSpan.FromSeconds(1));

        await writer.WriteAsync();

        Assert.Equal("flushed editor", recovery.Project!.Document.Title);
        Assert.Empty(errors.Operations);
    }

    [Fact]
    public async Task TimeoutFallsBackToDomainSnapshotAndReportsPossibleLoss()
    {
        var session = new DocumentSession();
        var recovery = new CapturingRecovery();
        var editor = new RecoveryEditor(token => Task.Delay(Timeout.InfiniteTimeSpan, token));
        var errors = new RecordingErrors();
        var writer = new EmergencyRecoveryWriter(
            session, recovery, editor, errors, TimeSpan.FromMilliseconds(20));

        await writer.WriteAsync();

        Assert.NotNull(recovery.Project);
        Assert.Contains(errors.Operations,
            operation => operation.Contains("possible editor input loss", StringComparison.Ordinal));
    }

    private sealed class CapturingRecovery : IDocumentRecoveryService
    {
        public DocumentProject? Project { get; private set; }
        public Task SaveAsync(DocumentProject project, CancellationToken cancellationToken = default)
        {
            Project = project;
            return Task.CompletedTask;
        }
        public Task<DocumentRecoverySnapshot?> GetLatestAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<DocumentRecoverySnapshot?>(null);
        public Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class RecoveryEditor(Func<CancellationToken, Task> flush) : IPageEditorGateway
    {
        public bool IsAttached => true;
        public event EventHandler? ContentChanged { add { } remove { } }
        public event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted { add { } remove { } }
        public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged { add { } remove { } }
        public event EventHandler<EditorPluginMessageEventArgs>? MessageReceived { add { } remove { } }
        public Task FlushAsync(CancellationToken cancellationToken = default) => flush(cancellationToken);
        public void ShowPage(PageContent page, DocumentSnapshot snapshot) { }
        public void Clear() { }
        public void Focus() { }
        public void InsertContent(JsonObject node, JsonObject? assets = null,
            EditorInsertionPlacement placement = EditorInsertionPlacement.Selection) { }
        public void ExecuteCommand(EditorCommand command) { }
        public void ExecutePluginCommand(string command, object? argument) { }
        public void SetZoom(double zoomFactor) { }
        public void Send(string pluginId, string messageType, JsonNode? payload = null, int contractVersion = 1) { }
    }

    private sealed class RecordingErrors : IErrorHandler
    {
        public List<string> Operations { get; } = [];
        public string LogsDirectory => Path.GetTempPath();
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true)
            => Operations.Add(operation);
    }
}
