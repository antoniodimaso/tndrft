using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MERD.Plugin.SDK;

/// <summary>
/// Immutable, host-neutral JSON payload exchanged across the plug-in boundary.
/// The SDK deliberately exposes bytes instead of a mutable JSON object model.
/// </summary>
[JsonConverter(typeof(PluginPayloadJsonConverter))]
public sealed class PluginPayload : IEquatable<PluginPayload>
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 128
    };

    private readonly ImmutableArray<byte> _utf8Json;

    private PluginPayload(ImmutableArray<byte> utf8Json)
    {
        _utf8Json = utf8Json;
    }

    public static PluginPayload EmptyObject { get; } = FromUtf8("{}"u8);

    public int Length => _utf8Json.Length;

    public static PluginPayload FromUtf8(ReadOnlySpan<byte> utf8Json)
    {
        var owned = ImmutableArray.Create(utf8Json.ToArray());
        using var document = JsonDocument.Parse(owned.AsMemory(), DocumentOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("A plug-in payload must be a JSON object.", nameof(utf8Json));
        }

        return new PluginPayload(owned);
    }

    public static PluginPayload FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return FromUtf8(Encoding.UTF8.GetBytes(json));
    }

    public byte[] ToArray() => _utf8Json.ToArray();

    public string ToJson() => Encoding.UTF8.GetString(_utf8Json.AsSpan());

    public T? Deserialize<T>(JsonSerializerOptions? options = null)
        => JsonSerializer.Deserialize<T>(_utf8Json.AsSpan(), options);

    /// <summary>Returns a detached value; changing it never mutates this payload.</summary>
    public JsonNode? this[string propertyName]
        => ToJsonObject()[propertyName]?.DeepClone();

    public bool ContainsKey(string propertyName) => ToJsonObject().ContainsKey(propertyName);

    public JsonObject ToJsonObject()
        => JsonNode.Parse(_utf8Json.AsSpan(), documentOptions: DocumentOptions)?.AsObject()
           ?? throw new JsonException("The plug-in payload is not a JSON object.");

    public JsonObject DeepClone() => ToJsonObject();

    public static implicit operator PluginPayload(JsonObject value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));
    }

    public static implicit operator JsonObject(PluginPayload value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.ToJsonObject();
    }

    public bool Equals(PluginPayload? other)
        => other is not null && _utf8Json.AsSpan().SequenceEqual(other._utf8Json.AsSpan());

    public override bool Equals(object? obj) => obj is PluginPayload other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var value in _utf8Json.AsSpan()) hash.Add(value);
        return hash.ToHashCode();
    }
}
