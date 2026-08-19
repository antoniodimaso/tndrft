using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using MERD.Application.Abstractions;
using MERD.Avalonia.Editor;
using MERD.Domain.Documents;
using MERD.Editor.Contracts;
using MERD.Extensibility.Registry;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class EditorMessageRouterTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void PluginMessagesAreAcceptedOnlyForTheActiveEditorGeneration()
    {
        var errors = new RecordingErrorHandler();
        using var lifecycle = new EditorWebViewLifecycle(errors);
        lifecycle.SetReady(true);
        lifecycle.SetTrustedNavigation();
        using var pageSession = new EditorPageSession
        {
            Generation = 7,
            IsDocumentReady = true,
            Page = new PageContent()
        };
        var router = new EditorMessageRouter(
            errors,
            lifecycle,
            pageSession,
            new TiptapDocumentMapper(new MerdPluginRegistry()),
            new EditorOperationRegistry(),
            new EditorSnapshotTransferBuffer(2, 4096),
            () => Task.CompletedTask,
            (_, _) => { });
        var received = new List<int>();
        router.MessageReceived += (_, message) => received.Add(message.Generation);

        router.OnWebMessageReceived(this, Message(pageSession.Page.Id, generation: 6));
        router.OnWebMessageReceived(this, Message(pageSession.Page.Id, generation: 7));

        Xunit.Assert.Equal([7], received);
        Xunit.Assert.Single(errors.Exceptions);
    }

    private static WebMessageReceivedEventArgs Message(Guid pageId, int generation)
    {
        var payload = new JsonObject
        {
            ["pluginId"] = "antoniodim.test",
            ["messageType"] = "activated",
            ["messageId"] = "message-1",
            ["contractVersion"] = 1,
            ["generation"] = generation,
            ["pageId"] = pageId.ToString("D"),
            ["data"] = new JsonObject { ["value"] = true }
        };
        return new WebMessageReceivedEventArgs
        {
            Body = JsonSerializer.Serialize(
                new EditorEnvelope(EditorMessageTypes.PluginMessage, payload),
                WebJson)
        };
    }

    private sealed class RecordingErrorHandler : IErrorHandler
    {
        public List<Exception> Exceptions { get; } = [];
        public string LogsDirectory => string.Empty;
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true) => Exceptions.Add(exception);
    }
}
