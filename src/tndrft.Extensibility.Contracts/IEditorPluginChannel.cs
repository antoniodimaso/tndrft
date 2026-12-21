using System.Text.Json.Nodes;

namespace tndrft.Extensibility.Contracts;

public interface IEditorPluginChannel
{
    bool IsAttached { get; }
    event EventHandler<EditorPluginMessageEventArgs>? MessageReceived;

    void Send(string pluginId, string messageType, JsonNode? payload = null, int contractVersion = 1);
}

public sealed class EditorPluginMessageEventArgs(
    string pluginId,
    string messageType,
    JsonNode? payload,
    int contractVersion,
    string messageId,
    Guid pageId,
    int generation) : EventArgs
{
    public string PluginId { get; } = pluginId;
    public string MessageType { get; } = messageType;
    public JsonNode? Payload { get; } = payload;
    public int ContractVersion { get; } = contractVersion;
    public string MessageId { get; } = messageId;
    public Guid PageId { get; } = pageId;
    public int Generation { get; } = generation;
}
