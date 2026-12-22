using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Editor;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Editor.Contracts;
using tndrft.Extensibility.Registry;
using tndrft.Presentation.Abstractions;
using Xunit;

namespace tndrft.ArchitectureChecks;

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
            new TiptapDocumentMapper(new PluginRegistry()),
            new EditorOperationRegistry(),
            new EditorSnapshotTransferBuffer(2, 4096),
            () => Task.CompletedTask,
            (_, _) => { },
            action => action());
        var received = new List<int>();
        router.MessageReceived += (_, message) => received.Add(message.Generation);

        router.OnWebMessageReceived(this, Message(pageSession.Page.Id, generation: 6));
        router.OnWebMessageReceived(this, Message(pageSession.Page.Id, generation: 7));

        Xunit.Assert.Equal([7], received);
        Xunit.Assert.Single(errors.Reports);
        Xunit.Assert.False(errors.Reports[0].NotifyUser);
        Xunit.Assert.Equal("discard stale plug-in message", errors.Reports[0].Operation);
    }

    [Fact]
    public void PluginMessageBoundaryRejectsEveryInvalidRoutingDimension()
    {
        AssertRejected(fixture => fixture.SendPlugin(version: EditorProtocol.CurrentVersion - 1));
        AssertRejected(fixture => fixture.SendPlugin(pageId: Guid.NewGuid()));
        AssertRejected(fixture => fixture.SendPlugin(generation: fixture.Session.Generation - 1));
        AssertRejected(fixture =>
        {
            fixture.Lifecycle.SetReady(false);
            fixture.SendPlugin();
        });
        AssertRejected(fixture =>
        {
            fixture.Session.IsDocumentReady = false;
            fixture.SendPlugin();
        });
        AssertRejected(fixture => fixture.SendPlugin(messageId: "not valid!"));
        AssertRejected(fixture => fixture.SendPlugin(
            data: new JsonObject { ["value"] = new string('x', EditorProtocol.MaxPluginPayloadCharacters) }));
    }

    [Fact]
    public void ChunkedTiptapSnapshotCommitsExactlyOnceToTheActivePage()
    {
        using var fixture = new RouterFixture();
        var mapper = new TiptapDocumentMapper(new PluginRegistry());
        var replacement = PageContent.Create([ParagraphBlock.FromText("from Tiptap")]);
        var payload = new JsonObject
        {
            ["pageId"] = fixture.Session.Page!.Id.ToString("D"),
            ["document"] = mapper.ToTiptapDocument(replacement)
        };
        var serialized = payload.ToJsonString();
        var committed = new List<PageContent>();
        fixture.Router.SnapshotCommitted += (_, value) => committed.Add(value.Content);

        fixture.Send(EditorMessageTypes.BeginSnapshotTransfer,
            new JsonObject { ["transferId"] = "snapshot-1" });
        fixture.Send(EditorMessageTypes.AppendSnapshotChunk,
            new JsonObject { ["transferId"] = "snapshot-1", ["chunk"] = serialized[..(serialized.Length / 2)] });
        fixture.Send(EditorMessageTypes.AppendSnapshotChunk,
            new JsonObject { ["transferId"] = "snapshot-1", ["chunk"] = serialized[(serialized.Length / 2)..] });
        fixture.Send(EditorMessageTypes.CommitSnapshotTransfer,
            new JsonObject { ["transferId"] = "snapshot-1" });

        var snapshot = Xunit.Assert.Single(committed);
        Xunit.Assert.Equal("from Tiptap", Xunit.Assert.IsType<ParagraphBlock>(Xunit.Assert.Single(snapshot.Blocks)).PlainText);
        Xunit.Assert.Empty(fixture.Errors.Exceptions);
    }

    [Fact]
    public async Task RouterProcessesLifecycleDirtyStatusSnapshotsAcknowledgementsAndErrors()
    {
        using var fixture = new RouterFixture();
        fixture.Lifecycle.SetReady(false);
        fixture.Lifecycle.SetTrustedNavigation();
        fixture.Send(EditorMessageTypes.Ready, null);
        Assert.True(fixture.Lifecycle.IsReady);
        Assert.Equal(1, fixture.Initializations);
        Assert.Equal("initialize editor content", Assert.Single(fixture.TrackedOperations));

        var contentChanges = 0;
        var statuses = new List<EditorStatusChangedEventArgs>();
        fixture.Router.ContentChanged += (_, _) => contentChanges++;
        fixture.Router.StatusChanged += (_, status) => statuses.Add(status);
        var status = Status(fixture.Session.Page!.Id);
        fixture.Send(EditorMessageTypes.Dirty, new JsonObject
        {
            ["pageId"] = fixture.Session.Page.Id.ToString("D"),
            ["status"] = status.DeepClone()
        });
        fixture.Send(EditorMessageTypes.Dirty, new JsonObject
        {
            ["pageId"] = Guid.NewGuid().ToString("D"),
            ["status"] = status.DeepClone()
        });
        var mixedStatus = status.DeepClone().AsObject();
        mixedStatus["paragraphRole"] = null;
        fixture.Send(EditorMessageTypes.StatusChanged, mixedStatus);
        fixture.Send(EditorMessageTypes.StatusChanged, Status(Guid.NewGuid()));
        fixture.Send(EditorMessageTypes.StatusChanged, new JsonObject { ["pageId"] = null });
        fixture.Send(EditorMessageTypes.StatusChanged, new JsonObject { ["wordCount"] = "invalid" });
        Assert.Equal(1, contentChanges);
        Assert.Equal(2, statuses.Count);
        Assert.Equal(1.25, statuses[0].ZoomFactor);
        Assert.Equal(ParagraphRole.Heading2, statuses[0].ParagraphRole);
        Assert.Null(statuses[1].ParagraphRole);
        Assert.True(statuses[0].BulletList);
        Assert.False(statuses[0].OrderedList);

        var mapper = new TiptapDocumentMapper(new PluginRegistry());
        var replacement = PageContent.Create([ParagraphBlock.FromText("snapshot")]);
        var (requestId, completion) = fixture.Operations.BeginSnapshot();
        fixture.Send(EditorMessageTypes.ContentChanged, new JsonObject
        {
            ["pageId"] = fixture.Session.Page.Id.ToString("D"),
            ["requestId"] = requestId,
            ["document"] = mapper.ToTiptapDocument(replacement),
            ["status"] = status.DeepClone()
        });
        await completion;
        Assert.Equal("snapshot", Assert.IsType<ParagraphBlock>(fixture.Session.Page.Blocks.Single()).PlainText);
        fixture.Send(EditorMessageTypes.ContentChanged, new JsonObject
        {
            ["pageId"] = Guid.NewGuid().ToString("D"),
            ["document"] = mapper.ToTiptapDocument(replacement)
        });

        var acknowledgement = fixture.Operations.BeginAcknowledgement("ack-1");
        fixture.Send(EditorMessageTypes.Acknowledged, new JsonObject
        {
            ["messageId"] = "ack-1", ["accepted"] = true, ["error"] = "none"
        });
        Assert.True((await acknowledgement).Accepted);
        fixture.Send(EditorMessageTypes.Acknowledged, null);
        fixture.Send(EditorMessageTypes.Acknowledged, new JsonObject { ["messageId"] = "missing" });

        fixture.Send(EditorMessageTypes.Error, new JsonObject
        {
            ["message"] = "failure",
            ["stack"] = "stack",
            ["pluginId"] = "test.plugin",
            ["kind"] = "initialization",
            ["source"] = "plugin.js",
            ["line"] = 4,
            ["column"] = 2,
            ["pageId"] = fixture.Session.Page.Id.ToString("D"),
            ["generation"] = fixture.Session.Generation,
            ["lastMessageType"] = "loadDocument",
            ["lastMessageId"] = "message-1"
        });
        fixture.Send(EditorMessageTypes.Error, new JsonObject
        {
            ["message"] = "The plug-in message targets a stale editor page or generation.",
            ["kind"] = "runtime"
        });
        fixture.Send(EditorMessageTypes.IncrementalUpdateApplied, null);
        fixture.Send("unknown-message", null);
        Assert.Contains(fixture.Errors.Exceptions, exception => exception.Message.Contains("plugin.js:4:2"));
        Assert.Contains(fixture.Errors.Exceptions, exception =>
            exception.Message.Contains("lastMessage=loadDocument", StringComparison.Ordinal));
    }

    [Fact]
    public void RouterRejectsUntrustedEmptyOversizedAndMalformedEnvelopes()
    {
        using var fixture = new RouterFixture();
        fixture.Lifecycle.ResetTrust();
        fixture.Router.OnWebMessageReceived(this, new WebMessageReceivedEventArgs { Body = "{}" });
        fixture.Lifecycle.SetTrustedNavigation();
        fixture.Router.OnWebMessageReceived(this, new WebMessageReceivedEventArgs { Body = string.Empty });
        fixture.Router.OnWebMessageReceived(this, new WebMessageReceivedEventArgs
        {
            Body = new string('x', EditorProtocol.MaxMessageCharacters + 1)
        });
        fixture.Router.OnWebMessageReceived(this, new WebMessageReceivedEventArgs { Body = "not-json" });
        Assert.Equal(4, fixture.Errors.Exceptions.Count);
    }

    private static JsonObject Status(Guid pageId) => new()
    {
        ["pageId"] = pageId.ToString("D"),
        ["wordCount"] = 3,
        ["characterCount"] = 12,
        ["canUndo"] = true,
        ["canRedo"] = false,
        ["bold"] = true,
        ["italic"] = false,
        ["underline"] = false,
        ["strike"] = false,
        ["paragraphRole"] = "heading2",
        ["fontFamily"] = "Inter",
        ["fontSize"] = 11,
        ["foreground"] = "#FF000000",
        ["highlight"] = null,
        ["alignment"] = "left",
        ["bulletList"] = true,
        ["orderedList"] = false,
        ["mixedFormatting"] = new JsonArray(),
        ["zoomFactor"] = 1.25
    };

    private static void AssertRejected(Action<RouterFixture> action)
    {
        using var fixture = new RouterFixture();
        action(fixture);
        Xunit.Assert.Empty(fixture.Received);
        Xunit.Assert.Single(fixture.Errors.Exceptions);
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
        public List<(Exception Exception, string Operation, bool NotifyUser)> Reports { get; } = [];
        public List<Exception> Exceptions { get; } = [];
        public string LogsDirectory => string.Empty;
        public void Run(string operation, Action action, bool notifyUser = true) => action();
        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();
        public void Report(Exception exception, string operation, bool notifyUser = true)
        {
            Reports.Add((exception, operation, notifyUser));
            Exceptions.Add(exception);
        }
    }

    private sealed class RouterFixture : IDisposable
    {
        public RouterFixture()
        {
            Lifecycle = new EditorWebViewLifecycle(Errors);
            Lifecycle.SetReady(true);
            Lifecycle.SetTrustedNavigation();
            Router = new EditorMessageRouter(
                Errors,
                Lifecycle,
                Session,
                new TiptapDocumentMapper(new PluginRegistry()),
                Operations,
                new EditorSnapshotTransferBuffer(2, 4096),
                () =>
                {
                    Initializations++;
                    return Task.CompletedTask;
                },
                (_, operation) => TrackedOperations.Add(operation),
                action => action());
            Router.MessageReceived += (_, message) => Received.Add(message.Generation);
        }

        public RecordingErrorHandler Errors { get; } = new();
        public EditorWebViewLifecycle Lifecycle { get; private set; }
        public EditorPageSession Session { get; } = new()
        {
            Generation = 7,
            IsDocumentReady = true,
            Page = PageContent.Create([ParagraphBlock.FromText("before")])
        };
        public EditorMessageRouter Router { get; }
        public EditorOperationRegistry Operations { get; } = new();
        public int Initializations { get; private set; }
        public List<string> TrackedOperations { get; } = [];
        public List<int> Received { get; } = [];

        public void SendPlugin(
            Guid? pageId = null,
            int? generation = null,
            int version = EditorProtocol.CurrentVersion,
            string messageId = "message-1",
            JsonNode? data = null)
        {
            var payload = new JsonObject
            {
                ["pluginId"] = "antoniodim.test",
                ["messageType"] = "activated",
                ["messageId"] = messageId,
                ["contractVersion"] = 1,
                ["generation"] = generation ?? Session.Generation,
                ["pageId"] = (pageId ?? Session.Page!.Id).ToString("D"),
                ["data"] = data?.DeepClone() ?? new JsonObject { ["value"] = true }
            };
            Send(EditorMessageTypes.PluginMessage, payload, version);
        }

        public void Send(string type, JsonNode? payload, int version = EditorProtocol.CurrentVersion)
        {
            Router.OnWebMessageReceived(this, new WebMessageReceivedEventArgs
            {
                Body = JsonSerializer.Serialize(new EditorEnvelope(type, payload, version), WebJson)
            });
        }

        public void Dispose()
        {
            Session.Dispose();
            Lifecycle.Dispose();
        }
    }
}
