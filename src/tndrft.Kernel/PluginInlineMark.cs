namespace tndrft.Kernel;

/// <summary>
/// A persistent, opaque annotation applied to an existing text range.
/// The host stores and transports it without interpreting the plug-in payload.
/// </summary>
public sealed record PluginInlineMark(
    Guid Id,
    string PluginId,
    string TypeId,
    int SchemaVersion,
    PluginPayload Payload)
{
    public static PluginInlineMark Create(
        Guid id,
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginPayload payload)
    {
        if (id == Guid.Empty) throw new ArgumentException("The annotation identifier cannot be empty.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeId);
        ArgumentOutOfRangeException.ThrowIfLessThan(schemaVersion, 1);
        ArgumentNullException.ThrowIfNull(payload);
        return new PluginInlineMark(id, pluginId, typeId, schemaVersion, payload);
    }
}
