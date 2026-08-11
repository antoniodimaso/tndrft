using System.Text.Json;
using System.Text.Json.Serialization;

namespace MERD.Plugin.SDK;

/// <summary>Writes the payload as its JSON object rather than as a CLR wrapper.</summary>
public sealed class PluginPayloadJsonConverter : JsonConverter<PluginPayload>
{
    public override PluginPayload Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("A plug-in payload must be a JSON object.");
        }

        return PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(document.RootElement));
    }

    public override void Write(Utf8JsonWriter writer, PluginPayload value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteRawValue(value.ToArray(), skipInputValidation: false);
    }
}
