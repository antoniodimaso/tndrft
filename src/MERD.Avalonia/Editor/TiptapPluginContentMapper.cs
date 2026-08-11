
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using static MERD.Avalonia.Editor.TiptapStyleMapper;

namespace MERD.Avalonia.Editor;

public sealed partial class TiptapDocumentMapper
{
    private JsonObject ToPluginBlockNode(PluginBlock block)
    {
        if (_plugins.TryGetDocumentBlock(block.PluginId, block.TypeId, out var registered)
            && registered is not null
            && IsSupportedSchema(block.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            && (registered.Contribution.ToEditorNode is not null || registered.Contribution.ToEditorNodeWithContext is not null))
        {
            try
            {
                var node = registered.Contribution.ToEditorNodeWithContext is { } contextualMapper
                    ? contextualMapper(block, this)
                    : registered.Contribution.ToEditorNode!(block)
                    ?? throw new InvalidDataException("The plug-in block mapper returned no editor node.");
                ValidateMappedNode(node, registered.Contribution.EditorNodeType, registered.Contribution.Id);
                AttachPluginState(node, CreatePluginBlockState(block));
                return node;
            }
            catch (Exception exception)
            {
                _errors?.Report(exception, $"map plug-in block '{block.PluginId}:{block.TypeId}' to the editor", notifyUser: false);
            }
        }

        return new JsonObject
        {
            ["type"] = "pluginBlock",
            ["attrs"] = new JsonObject
            {
                ["blockId"] = block.Id.ToString("D"),
                ["pluginId"] = block.PluginId,
                ["typeId"] = block.TypeId,
                ["schemaVersion"] = block.SchemaVersion,
                ["data"] = block.Data.DeepClone(),
                ["assetIds"] = ToGuidArray(block.AssetIds),
                ["fallback"] = ToFallback(block.Fallback),
                ["extensionData"] = ToExtensionData(block.ExtensionData),
                ["available"] = registered is not null
                    && IsSupportedSchema(block.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            }
        };
    }

    private static PluginBlock FromPluginBlockNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject
            ?? throw new InvalidDataException("The plug-in block has no attributes.");
        return new PluginBlock
        {
            Id = ParseGuid(attrs["blockId"]),
            PluginId = RequiredString(attrs["pluginId"], "plug-in identifier"),
            TypeId = RequiredString(attrs["typeId"], "plug-in content type"),
            SchemaVersion = PositiveInteger(attrs["schemaVersion"], "plug-in schema version"),
            Data = RequiredObject(attrs["data"], "plug-in block data"),
            AssetIds = ParseGuidArray(attrs["assetIds"] as JsonArray),
            Fallback = ParseFallback(attrs["fallback"] as JsonObject),
            ExtensionData = ParseExtensionData(attrs["extensionData"] as JsonObject)
        };
    }

    private DocumentBlock? FromRegisteredPluginNode(string? nodeType, JsonObject node)
    {
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            return null;
        }

        var registration = _plugins.DocumentBlocks.FirstOrDefault(item =>
            string.Equals(item.Contribution.EditorNodeType, nodeType, StringComparison.Ordinal));
        if (registration is null ||
            (registration.Contribution.FromEditorNode is null && registration.Contribution.FromEditorNodeWithContext is null))
        {
            return null;
        }

        try
        {
            var original = ParsePluginBlockState(node);
            var block = registration.Contribution.FromEditorNodeWithContext is { } contextualMapper
                ? contextualMapper(node, this)
                : registration.Contribution.FromEditorNode!(node)
                ?? throw new InvalidDataException("The plug-in block mapper returned no content.");
            block.Id = original?.Id ?? block.Id;
            block.PluginId = registration.Owner.Id;
            block.TypeId = registration.Contribution.TypeId;
            block.SchemaVersion = Math.Max(original?.SchemaVersion ?? 1, block.SchemaVersion);
            if (original is not null)
            {
                block.Data = MergeOpaqueData(original.Data, block.Data);
                block.AssetIds = original.AssetIds.Concat(block.AssetIds).Where(id => id != Guid.Empty).Distinct().ToList();
                block.Fallback ??= original.Fallback;
                block.ExtensionData = MergeExtensionData(original.ExtensionData, block.ExtensionData);
            }
            return block;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"Plug-in '{registration.Owner.Id}' could not map editor node '{nodeType}' back to document content.",
                exception);
        }
    }

    private JsonObject ToPluginInlineNode(PluginInlineContent content)
    {
        if (_plugins.TryGetInlineContent(content.PluginId, content.TypeId, out var registered)
            && registered is not null
            && IsSupportedSchema(content.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            && (registered.Contribution.ToEditorNode is not null || registered.Contribution.ToEditorNodeWithContext is not null))
        {
            try
            {
                var node = registered.Contribution.ToEditorNodeWithContext is { } contextualMapper
                    ? contextualMapper(content, this)
                    : registered.Contribution.ToEditorNode!(content)
                    ?? throw new InvalidDataException("The plug-in inline mapper returned no editor node.");
                ValidateMappedNode(node, registered.Contribution.EditorNodeType, registered.Contribution.Id);
                AttachPluginState(node, CreatePluginInlineState(content));
                return node;
            }
            catch (Exception exception)
            {
                _errors?.Report(exception, $"map plug-in inline content '{content.PluginId}:{content.TypeId}' to the editor", notifyUser: false);
            }
        }

        return new JsonObject
        {
            ["type"] = "pluginInline",
            ["attrs"] = new JsonObject
            {
                ["pluginId"] = content.PluginId,
                ["typeId"] = content.TypeId,
                ["schemaVersion"] = content.SchemaVersion,
                ["data"] = content.Data.DeepClone(),
                ["assetIds"] = ToGuidArray(content.AssetIds),
                ["fallback"] = ToFallback(content.Fallback),
                ["extensionData"] = ToExtensionData(content.ExtensionData),
                ["available"] = registered is not null
                    && IsSupportedSchema(content.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            }
        };
    }

    private static PluginInlineContent FromPluginInlineNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject
            ?? throw new InvalidDataException("The plug-in inline content has no attributes.");
        return new PluginInlineContent
        {
            PluginId = RequiredString(attrs["pluginId"], "plug-in identifier"),
            TypeId = RequiredString(attrs["typeId"], "plug-in content type"),
            SchemaVersion = PositiveInteger(attrs["schemaVersion"], "plug-in schema version"),
            Data = RequiredObject(attrs["data"], "plug-in inline data"),
            AssetIds = ParseGuidArray(attrs["assetIds"] as JsonArray),
            Fallback = ParseFallback(attrs["fallback"] as JsonObject),
            ExtensionData = ParseExtensionData(attrs["extensionData"] as JsonObject)
        };
    }

    private bool TryFromRegisteredPluginInline(string? nodeType, JsonObject node, out InlineRun? run)
    {
        run = null;
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            return false;
        }

        var registration = _plugins.InlineContents.FirstOrDefault(item =>
            string.Equals(item.Contribution.EditorNodeType, nodeType, StringComparison.Ordinal));
        if (registration is null ||
            (registration.Contribution.FromEditorNode is null && registration.Contribution.FromEditorNodeWithContext is null))
        {
            return false;
        }

        try
        {
            var original = ParsePluginInlineState(node);
            var content = registration.Contribution.FromEditorNodeWithContext is { } contextualMapper
                ? contextualMapper(node, this)
                : registration.Contribution.FromEditorNode!(node)
                ?? throw new InvalidDataException("The plug-in inline mapper returned no content.");
            content.PluginId = registration.Owner.Id;
            content.TypeId = registration.Contribution.TypeId;
            content.SchemaVersion = Math.Max(original?.SchemaVersion ?? 1, content.SchemaVersion);
            if (original is not null)
            {
                content.Data = MergeOpaqueData(original.Data, content.Data);
                content.AssetIds = original.AssetIds.Concat(content.AssetIds).Where(id => id != Guid.Empty).Distinct().ToList();
                content.Fallback ??= original.Fallback;
                content.ExtensionData = MergeExtensionData(original.ExtensionData, content.ExtensionData);
            }
            run = new InlineRun { PluginContent = content };
            return true;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException(
                $"Plug-in '{registration.Owner.Id}' could not map editor node '{nodeType}' back to inline content.",
                exception);
        }
    }

    private static JsonObject CreatePluginBlockState(PluginBlock block)
        => new()
        {
            ["blockId"] = block.Id.ToString("D"),
            ["pluginId"] = block.PluginId,
            ["typeId"] = block.TypeId,
            ["schemaVersion"] = block.SchemaVersion,
            ["data"] = block.Data.DeepClone(),
            ["assetIds"] = ToGuidArray(block.AssetIds),
            ["fallback"] = ToFallback(block.Fallback),
            ["extensionData"] = ToExtensionData(block.ExtensionData)
        };

    private static JsonObject CreatePluginInlineState(PluginInlineContent content)
        => new()
        {
            ["pluginId"] = content.PluginId,
            ["typeId"] = content.TypeId,
            ["schemaVersion"] = content.SchemaVersion,
            ["data"] = content.Data.DeepClone(),
            ["assetIds"] = ToGuidArray(content.AssetIds),
            ["fallback"] = ToFallback(content.Fallback),
            ["extensionData"] = ToExtensionData(content.ExtensionData)
        };

    private static void AttachPluginState(JsonObject node, JsonObject state)
    {
        if (node["attrs"] is not JsonObject attributes)
        {
            attributes = [];
            node["attrs"] = attributes;
        }
        attributes["merdPluginState"] = state;
    }

    private static PluginBlock? ParsePluginBlockState(JsonObject node)
    {
        var state = (node["attrs"] as JsonObject)?["merdPluginState"] as JsonObject;
        if (state is null)
        {
            return null;
        }
        return FromPluginBlockNode(new JsonObject { ["attrs"] = state.DeepClone() });
    }

    private static PluginInlineContent? ParsePluginInlineState(JsonObject node)
    {
        var state = (node["attrs"] as JsonObject)?["merdPluginState"] as JsonObject;
        if (state is null)
        {
            return null;
        }
        return FromPluginInlineNode(new JsonObject { ["attrs"] = state.DeepClone() });
    }

    private static JsonObject MergeOpaqueData(JsonObject original, JsonObject updated)
    {
        var result = original.DeepClone() as JsonObject ?? [];
        MergeObject(result, updated);
        return result;
    }

    private static void MergeObject(JsonObject target, JsonObject updates)
    {
        foreach (var (key, value) in updates)
        {
            if (value is JsonObject updateObject && target[key] is JsonObject targetObject)
            {
                MergeObject(targetObject, updateObject);
            }
            else
            {
                target[key] = value?.DeepClone();
            }
        }
    }

    private static Dictionary<string, JsonElement>? MergeExtensionData(
        Dictionary<string, JsonElement>? original,
        Dictionary<string, JsonElement>? updated)
    {
        if ((original is null || original.Count == 0) && (updated is null || updated.Count == 0))
        {
            return null;
        }

        var result = original is null
            ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            : new Dictionary<string, JsonElement>(original, StringComparer.Ordinal);
        if (updated is not null)
        {
            foreach (var (key, value) in updated)
            {
                result[key] = value;
            }
        }
        return result;
    }

    private static void ValidateMappedNode(JsonObject node, string? expectedNodeType, string contributionId)
    {
        var actualNodeType = node["type"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(expectedNodeType)
            || !string.Equals(actualNodeType, expectedNodeType, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Content contribution '{contributionId}' returned editor node '{actualNodeType ?? "<missing>"}' instead of '{expectedNodeType ?? "<missing>"}'.");
        }
    }

    private static bool IsSupportedSchema(int value, int minimum, int maximum)
        => value >= minimum && value <= maximum;

    private static JsonArray ToGuidArray(IEnumerable<Guid> values)
    {
        var result = new JsonArray();
        foreach (var value in values)
        {
            result.Add(value.ToString("D"));
        }
        return result;
    }

    private static List<Guid> ParseGuidArray(JsonArray? values)
    {
        if (values is null) return [];
        var result = new List<Guid>(values.Count);
        foreach (var value in values)
        {
            var id = ParseGuid(value);
            if (!result.Contains(id)) result.Add(id);
        }
        return result;
    }

    private static JsonObject? ToFallback(PluginContentFallback? fallback)
    {
        if (fallback is null)
        {
            return null;
        }

        var result = ToExtensionData(fallback.ExtensionData) ?? [];
        result["label"] = fallback.Label;
        result["plainText"] = fallback.PlainText;
        result["previewAssetId"] = fallback.PreviewAssetId?.ToString("D");
        return result;
    }

    private static JsonObject? ToExtensionData(Dictionary<string, JsonElement>? extensionData)
    {
        if (extensionData is null || extensionData.Count == 0)
        {
            return null;
        }

        var result = new JsonObject();
        foreach (var (key, value) in extensionData)
        {
            result[key] = JsonNode.Parse(value.GetRawText());
        }
        return result;
    }

    private static Dictionary<string, JsonElement>? ParseExtensionData(JsonObject? extensionData)
        => extensionData is null || extensionData.Count == 0
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(extensionData.ToJsonString());

    private static PluginContentFallback? ParseFallback(JsonObject? fallback)
    {
        if (fallback is null)
        {
            return null;
        }

        var extensionData = fallback.DeepClone() as JsonObject ?? [];
        extensionData.Remove("label");
        extensionData.Remove("plainText");
        extensionData.Remove("previewAssetId");
        return new PluginContentFallback
        {
            Label = fallback["label"]?.GetValue<string>() ?? "Plug-in content",
            PlainText = fallback["plainText"]?.GetValue<string>(),
            PreviewAssetId = Guid.TryParse(fallback["previewAssetId"]?.GetValue<string>(), out var id) ? id : null,
            ExtensionData = ParseExtensionData(extensionData)
        };
    }

}

