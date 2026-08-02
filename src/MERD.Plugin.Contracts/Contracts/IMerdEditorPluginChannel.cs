using System.Text.Json.Nodes;

namespace MERD.Extensibility.Contracts;

/// <summary>
/// Narrow, plug-in-safe channel for messages exchanged with editor extensions.
/// It deliberately does not expose page loading, document persistence, or editor UI controls.
/// </summary>
public interface IMerdEditorPluginChannel
{
    bool IsAttached { get; }
    event EventHandler<MerdEditorPluginMessageEventArgs>? MessageReceived;

    void Send(string pluginId, string messageType, JsonNode? payload = null);
}

public sealed class MerdEditorPluginMessageEventArgs(
    string pluginId,
    string messageType,
    JsonNode? payload) : EventArgs
{
    public string PluginId { get; } = pluginId;
    public string MessageType { get; } = messageType;
    public JsonNode? Payload { get; } = payload;
}
