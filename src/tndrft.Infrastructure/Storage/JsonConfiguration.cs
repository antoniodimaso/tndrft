using System.Text.Json;
using System.Text.Json.Serialization;

namespace tndrft.Infrastructure.Storage;

internal static class JsonConfiguration
{
    public static JsonSerializerOptions Create(bool indented = false) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = indented,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        AllowDuplicateProperties = false,
        AllowOutOfOrderMetadataProperties = true,
        MaxDepth = 128,
        NumberHandling = JsonNumberHandling.Strict
    };
}
