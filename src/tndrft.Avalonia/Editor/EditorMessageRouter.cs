using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Avalonia.Services;
using tndrft.Domain;
using tndrft.Domain.Documents;
using tndrft.Domain.Validation;
using tndrft.Editor.Contracts;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;

namespace tndrft.Avalonia.Editor;





internal sealed class EditorMessageRouter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IErrorHandler _errors;
    private readonly EditorWebViewLifecycle _webViewLifecycle;
    private readonly EditorPageSession _pageSession;
    private readonly TiptapDocumentMapper _mapper;
    private readonly EditorOperationRegistry _operations;
    private readonly EditorSnapshotTransferBuffer _snapshotTransfers;
    private readonly Func<Task> _initializeReadyEditorAsync;
    private readonly Action<Task, string> _track;
    private readonly Action<Action> _dispatch;

    public EditorMessageRouter(
        IErrorHandler errors,
        EditorWebViewLifecycle webViewLifecycle,
        EditorPageSession pageSession,
        TiptapDocumentMapper mapper,
        EditorOperationRegistry operations,
        EditorSnapshotTransferBuffer snapshotTransfers,
        Func<Task> initializeReadyEditorAsync,
        Action<Task, string> track,
        Action<Action>? dispatch = null)
    {
        _errors = errors;
        _webViewLifecycle = webViewLifecycle;
        _pageSession = pageSession;
        _mapper = mapper;
        _operations = operations;
        _snapshotTransfers = snapshotTransfers;
        _initializeReadyEditorAsync = initializeReadyEditorAsync;
        _track = track;
        _dispatch = dispatch ?? DispatchToUi;
    }

    public event EventHandler? ContentChanged;
    public event EventHandler<EditorPageSnapshotEventArgs>? SnapshotCommitted;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<EditorPluginMessageEventArgs>? MessageReceived;

    public void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (!_webViewLifecycle.IsTrustedNavigation)
        {
            _errors.Report(
                new InvalidDataException("A message from an untrusted editor navigation was rejected."),
                "process editor message",
                notifyUser: false);
            return;
        }

        var body = e.Body;
        if (string.IsNullOrWhiteSpace(body))
        {
            _errors.Report(new InvalidDataException("The embedded editor sent an empty message."), "process editor message");
            return;
        }
        if (body.Length > EditorProtocol.MaxMessageCharacters)
        {
            _errors.Report(
                new InvalidDataException("The embedded editor message exceeds the allowed size."),
                "process editor message");
            return;
        }

        _dispatch(() => ProcessWebMessage(body));
    }

    private static void DispatchToUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    private void ProcessWebMessage(string body)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<EditorEnvelope>(body, JsonOptions)
                ?? throw new InvalidDataException("The editor sent an empty message.");
            if (envelope.Version != EditorProtocol.CurrentVersion)
            {
                throw new InvalidDataException(
                    $"Unsupported editor protocol version {envelope.Version}; expected {EditorProtocol.CurrentVersion}.");
            }

            switch (envelope.Type)
            {
                case EditorMessageTypes.Ready:
                    _webViewLifecycle.SetReady(true);
                    _track(_initializeReadyEditorAsync(), "initialize editor content");
                    break;

                case EditorMessageTypes.ContentChanged:
                    ApplyContentChanged(envelope.Payload);
                    break;

                case EditorMessageTypes.BeginSnapshotTransfer:
                    _snapshotTransfers.Begin(envelope.Payload);
                    break;

                case EditorMessageTypes.AppendSnapshotChunk:
                    _snapshotTransfers.Append(envelope.Payload);
                    break;

                case EditorMessageTypes.CommitSnapshotTransfer:
                    ApplyContentChanged(_snapshotTransfers.Commit(envelope.Payload));
                    break;

                case EditorMessageTypes.Dirty:
                    if (IsCurrentPage(envelope.Payload))
                    {
                        ContentChanged?.Invoke(this, EventArgs.Empty);
                        ApplyStatus((envelope.Payload as JsonObject)?["status"]);
                    }
                    break;

                case EditorMessageTypes.StatusChanged:
                    ApplyStatus(envelope.Payload);
                    break;

                case EditorMessageTypes.IncrementalUpdateApplied:


                    break;

                case EditorMessageTypes.Acknowledged:
                    ApplyAcknowledgement(envelope.Payload);
                    break;

                case EditorMessageTypes.PluginMessage:
                    ApplyPluginMessage(envelope.Payload);
                    break;

                case EditorMessageTypes.Error:
                    var errorPayload = envelope.Payload as JsonObject;
                    var message = errorPayload?["message"]?.GetValue<string>() ?? "Unknown Tiptap error.";
                    var stack = errorPayload?["stack"]?.GetValue<string>();
                    var pluginId = errorPayload?["pluginId"]?.GetValue<string>();
                    var kind = errorPayload?["kind"]?.GetValue<string>() ?? "runtime";
                    var source = errorPayload?["source"]?.GetValue<string>();
                    var line = errorPayload?["line"]?.GetValue<int?>();
                    var column = errorPayload?["column"]?.GetValue<int?>();
                    var pageId = errorPayload?["pageId"]?.GetValue<string>();
                    var generation = errorPayload?["generation"]?.GetValue<long?>();
                    var lastMessageType = errorPayload?["lastMessageType"]?.GetValue<string>();
                    var lastMessageId = errorPayload?["lastMessageId"]?.GetValue<string>();
                    var context = string.IsNullOrWhiteSpace(source)
                        ? string.Empty
                        : $" ({source}:{line ?? 0}:{column ?? 0})";
                    var runtimeContext = new List<string>(capacity: 4);
                    if (!string.IsNullOrWhiteSpace(pageId)) runtimeContext.Add($"pageId={pageId}");
                    if (generation is not null) runtimeContext.Add($"generation={generation.Value}");
                    if (!string.IsNullOrWhiteSpace(lastMessageType))
                        runtimeContext.Add($"lastMessage={lastMessageType}");
                    if (!string.IsNullOrWhiteSpace(lastMessageId))
                        runtimeContext.Add($"lastMessageId={lastMessageId}");
                    if (runtimeContext.Count > 0) context += $" [{string.Join(", ", runtimeContext)}]";
                    var diagnostic = string.IsNullOrWhiteSpace(stack)
                        ? $"{message}{context}"
                        : $"{message}{context}{Environment.NewLine}{stack}";
                    _errors.Report(
                        new InvalidOperationException(diagnostic),
                        string.IsNullOrWhiteSpace(pluginId) ? "Tiptap editor" : $"Tiptap plug-in '{pluginId}'",
                        notifyUser: !string.Equals(kind, "runtime", StringComparison.OrdinalIgnoreCase)
                            && !IsExpectedStaleMessage(message));
                    break;

                default:
                    throw new InvalidDataException($"Unsupported editor message type '{envelope.Type}'.");
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            _errors.Report(exception, "process editor message");
        }
    }

    private static bool IsExpectedStaleMessage(string message)
        => string.Equals(
            message,
            "The plug-in message targets a stale editor page or generation.",
            StringComparison.Ordinal);

    private bool ApplyContent(JsonNode? payload)
    {
        if (_pageSession.Page is null || payload is not JsonObject objectPayload)
        {
            return false;
        }

        var pageIdText = objectPayload["pageId"]?.GetValue<string>();
        if (!Guid.TryParse(pageIdText, out var pageId) || pageId != _pageSession.Page.Id)
        {


            return false;
        }

        _pageSession.Page = _mapper.ApplyTiptapDocument(objectPayload["document"], _pageSession.Page);
        SnapshotCommitted?.Invoke(this, new EditorPageSnapshotEventArgs(_pageSession.Page.Id, _pageSession.Page));
        return true;
    }

    private void ApplyContentChanged(JsonNode? payload)
    {
        try
        {
            if (ApplyContent(payload))
            {
                ApplyStatus((payload as JsonObject)?["status"]);
                CompleteSnapshot(payload);
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {



            FailSnapshot(payload, exception);
            throw;
        }
    }

    private bool IsCurrentPage(JsonNode? payload)
    {
        if (_pageSession.Page is null || payload is not JsonObject objectPayload)
        {
            return false;
        }

        return Guid.TryParse(objectPayload["pageId"]?.GetValue<string>(), out var pageId)
            && pageId == _pageSession.Page.Id;
    }

    private void ApplyPluginMessage(JsonNode? payload)
    {
        if (payload is not JsonObject value)
        {
            throw new InvalidDataException("The editor sent an invalid plug-in message.");
        }

        var pluginId = value["pluginId"]?.GetValue<string>();
        var messageType = value["messageType"]?.GetValue<string>();
        var messageId = value["messageId"]?.GetValue<string>();
        var contractVersion = value["contractVersion"]?.GetValue<int?>();
        var generation = value["generation"]?.GetValue<int?>();
        var pageIdText = value["pageId"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(messageType)
            || !IsValidMessageIdentity(messageId) || contractVersion is null or <= 0
            || generation is null or < 0 || !Guid.TryParse(pageIdText, out var pageId))
        {
            throw new InvalidDataException("The editor sent an invalid plug-in message.");
        }

        _ = PluginId.Parse(pluginId);
        _ = PluginMessageId.Parse(messageType);

        if (generation.Value != _pageSession.Generation
            || !_webViewLifecycle.IsReady
            || !_pageSession.IsDocumentReady
            || _pageSession.Page is null
            || pageId != _pageSession.Page.Id)
        {
            _errors.Report(
                new InvalidDataException("The editor sent an obsolete plug-in message; it was discarded."),
                "discard stale plug-in message",
                notifyUser: false);
            return;
        }

        var data = value["data"]?.DeepClone();
        if ((data?.ToJsonString().Length ?? 0) > EditorProtocol.MaxPluginPayloadCharacters)
            throw new InvalidDataException("The editor plug-in payload exceeds the allowed size.");

        MessageReceived?.Invoke(this, new EditorPluginMessageEventArgs(
            pluginId,
            messageType,
            data,
            contractVersion.Value,
            messageId!,
            pageId,
            generation.Value));
    }

    private static bool IsValidMessageIdentity(string? value)
        => value is { Length: > 0 and <= 128 }
           && value.All(character => char.IsAsciiLetterOrDigit(character)
               || character is '.' or '_' or ':' or '-');

    private void ApplyStatus(JsonNode? payload)
    {
        if (payload is null) return;
        try
        {
            if (payload is JsonObject statusPayload && statusPayload.TryGetPropertyValue("pageId", out var pageIdNode))
            {
                var pageIdText = pageIdNode?.GetValue<string>();
                if (_pageSession.Page is null)
                {
                    if (!string.IsNullOrWhiteSpace(pageIdText)) return;
                }
                else if (!Guid.TryParse(pageIdText, out var pageId) || pageId != _pageSession.Page.Id)
                {
                    return;
                }
            }

            var status = payload.Deserialize<EditorStatus>(JsonOptions);
            if (status is null) return;
            var zoom = (payload as JsonObject)?["zoomFactor"]?.GetValue<double?>() ?? 1d;
            StatusChanged?.Invoke(this, new EditorStatusChangedEventArgs(
                status.WordCount,
                status.CharacterCount,
                zoom,
                status.CanUndo,
                status.CanRedo,
                status.Bold,
                status.Italic,
                status.Underline,
                status.Strike,
                status.ParagraphRole is { } role ? TiptapStructureMapper.ParseRole(role) : null,
                status.Alignment,
                status.FontFamily,
                status.FontSize,
                status.Foreground,
                status.Highlight,
                status.BulletList,
                status.OrderedList));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            _errors.Report(exception, "read editor status", notifyUser: false);
        }
    }

    private void CompleteSnapshot(JsonNode? payload)
        => _operations.CompleteSnapshot(SnapshotRequestId(payload));

    private void ApplyAcknowledgement(JsonNode? payload)
    {
        if (payload is not JsonObject value
            || value["messageId"]?.GetValue<string>() is not { Length: > 0 } messageId
            || !_operations.TryGetAcknowledgement(messageId, out var completion))
        {
            throw new InvalidDataException("The editor sent an invalid message acknowledgement.");
        }

        var accepted = value["accepted"]?.GetValue<bool>() ?? false;
        var error = value["error"]?.GetValue<string>();
        completion.TrySetResult(new EditorAcknowledgement(messageId, accepted, error));
    }

    private void FailSnapshot(JsonNode? payload, Exception exception)
        => _operations.FailSnapshot(SnapshotRequestId(payload), exception);

    private static string? SnapshotRequestId(JsonNode? payload)
    {
        if ((payload as JsonObject)?["requestId"] is JsonValue value
            && value.TryGetValue<string>(out var requestId)
            && !string.IsNullOrWhiteSpace(requestId))
        {
            return requestId;
        }
        return null;
    }
}
