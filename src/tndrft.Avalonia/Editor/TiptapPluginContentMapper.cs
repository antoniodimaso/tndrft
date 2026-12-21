
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Immutable;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using static tndrft.Avalonia.Editor.TiptapStyleMapper;

namespace tndrft.Avalonia.Editor;

internal sealed class TiptapPluginContentMapper
{
    private readonly IReadOnlyPluginRegistry _plugins;
    private readonly IErrorHandler? _errors;
    private readonly IEditorMappingContext _context;
    private readonly object _lookupCacheGate = new();
    private Dictionary<string, RegisteredContribution<ProjectDocumentBlockContribution>> _documentBlocksByEditorNodeType = [];
    private Dictionary<string, RegisteredContribution<HostInlineContentContribution>> _inlineContentsByEditorNodeType = [];
    private long _lookupVersion;

    internal long LookupVersion => Volatile.Read(ref _lookupVersion);

    public TiptapPluginContentMapper(
        IReadOnlyPluginRegistry plugins,
        IErrorHandler? errors,
        IEditorMappingContext context)
    {
        _plugins = plugins;
        _errors = errors;
        _context = context;
        RefreshLookupCaches();
    }

    private static string RequiredString(JsonNode? node, string name)
    {
        var value = node?.GetValue<string>();
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidDataException($"The editor content has no {name}.");
    }

    private static int PositiveInteger(JsonNode? node, string name)
    {
        var value = node?.GetValue<int?>();
        return value is > 0
            ? value.Value
            : throw new InvalidDataException($"The editor content has an invalid {name}.");
    }

    private static JsonObject RequiredObject(JsonNode? node, string name)
        => node is JsonObject value
            ? value.DeepClone().AsObject()
            : throw new InvalidDataException($"The editor content has invalid {name}.");

    private static Guid ParseGuid(JsonNode? node)
    {
        if (Guid.TryParse(node?.GetValue<string>(), out var value) && value != Guid.Empty)
        {
            return value;
        }
        throw new InvalidDataException("The editor content has an invalid identifier.");
    }

    internal JsonObject ToPluginBlockNode(PluginBlock block)
    {
        if (_plugins.TryGetDocumentBlock(block.PluginId, block.TypeId, out var registered)
            && registered is not null
            && IsSupportedSchema(block.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            && (registered.Contribution.ToEditorNode is not null || registered.Contribution.ToEditorNodeWithContext is not null))
        {
            try
            {
                var node = registered.Contribution.ToEditorNodeWithContext is { } contextualMapper
                    ? contextualMapper(block, _context)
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
                ["fallback"] = ToFallback(block.RecoveryRepresentation),
                ["extensionData"] = ToExtensionData(block.ExtensionData),
                ["available"] = registered is not null
                    && IsSupportedSchema(block.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            }
        };
    }

    internal static PluginBlock FromPluginBlockNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject
            ?? throw new InvalidDataException("The plug-in block has no attributes.");
        return PluginBlock.Create(
            ParseGuid(attrs["blockId"]),
            RequiredString(attrs["pluginId"], "plug-in identifier"),
            RequiredString(attrs["typeId"], "plug-in content type"),
            PositiveInteger(attrs["schemaVersion"], "plug-in schema version"),
            PluginPayload.FromJsonObject(RequiredObject(attrs["data"], "plug-in block data")),
            ParseGuidArray(attrs["assetIds"] as JsonArray),
            ParseFallback(attrs["fallback"] as JsonObject),
            ParseExtensionData(attrs["extensionData"] as JsonObject));
    }

    internal PluginBlock? FromRegisteredPluginNode(string? nodeType, JsonObject node)
    {
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            return null;
        }

        if (!TryGetDocumentBlockRegistration(nodeType, out var registration) ||
            (registration.Contribution.FromEditorNode is null && registration.Contribution.FromEditorNodeWithContext is null))
        {
            return null;
        }

        try
        {
            var original = ParsePluginBlockState(node);
            var block = registration.Contribution.FromEditorNodeWithContext is { } contextualMapper
                ? contextualMapper(node, _context)
                : registration.Contribution.FromEditorNode!(node)
                ?? throw new InvalidDataException("The plug-in block mapper returned no content.");
            block = block.WithIdentity(
                original?.Id ?? block.Id,
                registration.Owner.Id,
                registration.Contribution.TypeId,
                Math.Max(original?.SchemaVersion ?? 1, block.SchemaVersion));
            if (original is not null)
            {
                block = block.WithContent(
                    PluginPayload.FromJsonObject(
                        MergeOpaqueData(original.Data.ToJsonObject(), block.Data.ToJsonObject())),
                    original.AssetIds.Concat(block.AssetIds).Where(id => id != Guid.Empty).Distinct(),
                    block.RecoveryRepresentation ?? original.RecoveryRepresentation,
                    MergeExtensionData(original.ExtensionData, block.ExtensionData));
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

    internal JsonObject ToPluginInlineNode(PluginInlineContent content)
    {
        if (_plugins.TryGetInlineContent(content.PluginId, content.TypeId, out var registered)
            && registered is not null
            && IsSupportedSchema(content.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            && (registered.Contribution.ToEditorNode is not null || registered.Contribution.ToEditorNodeWithContext is not null))
        {
            try
            {
                var node = registered.Contribution.ToEditorNodeWithContext is { } contextualMapper
                    ? contextualMapper(content, _context)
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
                ["fallback"] = ToFallback(content.RecoveryRepresentation),
                ["extensionData"] = ToExtensionData(content.ExtensionData),
                ["available"] = registered is not null
                    && IsSupportedSchema(content.SchemaVersion, registered.Contribution.MinimumReadableSchemaVersion, registered.Contribution.CurrentSchemaVersion)
            }
        };
    }

    internal static PluginInlineContent FromPluginInlineNode(JsonObject node)
    {
        var attrs = node["attrs"] as JsonObject
            ?? throw new InvalidDataException("The plug-in inline content has no attributes.");
        return PluginInlineContent.Create(
            RequiredString(attrs["pluginId"], "plug-in identifier"),
            RequiredString(attrs["typeId"], "plug-in content type"),
            PositiveInteger(attrs["schemaVersion"], "plug-in schema version"),
            PluginPayload.FromJsonObject(RequiredObject(attrs["data"], "plug-in inline data")),
            ParseGuidArray(attrs["assetIds"] as JsonArray),
            ParseFallback(attrs["fallback"] as JsonObject),
            ParseExtensionData(attrs["extensionData"] as JsonObject));
    }

    internal bool TryFromRegisteredPluginInline(string? nodeType, JsonObject node, out InlineRun? run)
    {
        run = null;
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            return false;
        }

        if (!TryGetInlineContentRegistration(nodeType, out var registration) ||
            (registration.Contribution.FromEditorNode is null && registration.Contribution.FromEditorNodeWithContext is null))
        {
            return false;
        }

        try
        {
            var original = ParsePluginInlineState(node);
            var content = registration.Contribution.FromEditorNodeWithContext is { } contextualMapper
                ? contextualMapper(node, _context)
                : registration.Contribution.FromEditorNode!(node)
                ?? throw new InvalidDataException("The plug-in inline mapper returned no content.");
            content = content.WithIdentity(
                registration.Owner.Id,
                registration.Contribution.TypeId,
                Math.Max(original?.SchemaVersion ?? 1, content.SchemaVersion));
            if (original is not null)
            {
                content = content.WithContent(
                    PluginPayload.FromJsonObject(
                        MergeOpaqueData(original.Data.ToJsonObject(), content.Data.ToJsonObject())),
                    original.AssetIds.Concat(content.AssetIds).Where(id => id != Guid.Empty).Distinct(),
                    content.RecoveryRepresentation ?? original.RecoveryRepresentation,
                    MergeExtensionData(original.ExtensionData, content.ExtensionData));
            }
            run = InlineRun.Create(Guid.NewGuid(), string.Empty, TextStyle.Default, content);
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
            ["fallback"] = ToFallback(block.RecoveryRepresentation),
            ["extensionData"] = ToExtensionData(block.ExtensionData)
        };

    private bool TryGetDocumentBlockRegistration(
        string nodeType,
        out RegisteredContribution<ProjectDocumentBlockContribution> registration)
    {
        lock (_lookupCacheGate)
        {
            if (_documentBlocksByEditorNodeType.TryGetValue(nodeType, out registration!))
            {
                return true;
            }

            // The native editor is created before external plug-ins finish
            // registering their contributions. Refresh only on a miss so the
            // normal mapping path remains O(1), while late registrations are
            // visible without requiring a second editor instance.
            RefreshLookupCaches();
            return _documentBlocksByEditorNodeType.TryGetValue(nodeType, out registration!);
        }
    }

    private bool TryGetInlineContentRegistration(
        string nodeType,
        out RegisteredContribution<HostInlineContentContribution> registration)
    {
        lock (_lookupCacheGate)
        {
            if (_inlineContentsByEditorNodeType.TryGetValue(nodeType, out registration!))
            {
                return true;
            }

            RefreshLookupCaches();
            return _inlineContentsByEditorNodeType.TryGetValue(nodeType, out registration!);
        }
    }

    private void RefreshLookupCaches()
    {
        _documentBlocksByEditorNodeType = _plugins.DocumentBlocks
            .Where(item => !string.IsNullOrWhiteSpace(item.Contribution.EditorNodeType))
            .GroupBy(item => item.Contribution.EditorNodeType!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        _inlineContentsByEditorNodeType = _plugins.InlineContents
            .Where(item => !string.IsNullOrWhiteSpace(item.Contribution.EditorNodeType))
            .GroupBy(item => item.Contribution.EditorNodeType!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        Interlocked.Increment(ref _lookupVersion);
    }

    private static JsonObject CreatePluginInlineState(PluginInlineContent content)
        => new()
        {
            ["pluginId"] = content.PluginId,
            ["typeId"] = content.TypeId,
            ["schemaVersion"] = content.SchemaVersion,
            ["data"] = content.Data.DeepClone(),
            ["assetIds"] = ToGuidArray(content.AssetIds),
            ["fallback"] = ToFallback(content.RecoveryRepresentation),
            ["extensionData"] = ToExtensionData(content.ExtensionData)
        };

    private static void AttachPluginState(JsonObject node, JsonObject state)
    {
        if (node["attrs"] is not JsonObject attributes)
        {
            attributes = [];
            node["attrs"] = attributes;
        }
        attributes["pluginState"] = state;
    }

    private static PluginBlock? ParsePluginBlockState(JsonObject node)
    {
        var state = (node["attrs"] as JsonObject)?["pluginState"] as JsonObject;
        if (state is null)
        {
            return null;
        }
        return FromPluginBlockNode(new JsonObject { ["attrs"] = state.DeepClone() });
    }

    private static PluginInlineContent? ParsePluginInlineState(JsonObject node)
    {
        var state = (node["attrs"] as JsonObject)?["pluginState"] as JsonObject;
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

    private static PluginPayload? MergeExtensionData(
        PluginPayload? original,
        PluginPayload? updated)
    {
        if ((original is null || original.Length == 0) && (updated is null || updated.Length == 0))
        {
            return null;
        }

        var result = original?.ToJsonObject() ?? [];
        if (updated is not null)
        {
            foreach (var (key, value) in updated.ToJsonObject())
            {
                result[key] = value?.DeepClone();
            }
        }
        return result.Count == 0 ? null : PluginPayload.FromJsonObject(result);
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

    private static ImmutableArray<Guid> ParseGuidArray(JsonArray? values)
    {
        if (values is null) return [];
        var seen = new HashSet<Guid>();
        var result = new List<Guid>(values.Count);
        foreach (var value in values)
        {
            var id = ParseGuid(value);
            if (seen.Add(id)) result.Add(id);
        }
        return result.ToImmutableArray();
    }

    private static JsonObject? ToFallback(PluginRecoveryRepresentation? fallback)
    {
        if (fallback is null)
        {
            return null;
        }

        var result = ToExtensionData(fallback.ExtensionData) ?? [];
        result["label"] = fallback.Label;
        if (fallback.PlainText is not null)
        {
            result["plainText"] = fallback.PlainText;
        }
        if (fallback.PreviewAssetId is not null)
        {
            result["previewAssetId"] = fallback.PreviewAssetId.Value.ToString("D");
        }
        return result;
    }

    private static JsonObject? ToExtensionData(PluginPayload? extensionData)
    {
        if (extensionData is null || extensionData.Length == 0)
        {
            return null;
        }

        return extensionData.ToJsonObject();
    }

    private static PluginPayload? ParseExtensionData(JsonObject? extensionData)
    {
        if (extensionData is null || extensionData.Count == 0)
        {
            return null;
        }

        return PluginPayload.FromUtf8(
            JsonSerializer.SerializeToUtf8Bytes(extensionData));
    }

    private static PluginRecoveryRepresentation? ParseFallback(JsonObject? fallback)
    {
        if (fallback is null)
        {
            return null;
        }

        var extensionData = fallback.DeepClone() as JsonObject ?? [];
        extensionData.Remove("label");
        extensionData.Remove("plainText");
        extensionData.Remove("previewAssetId");
        return PluginRecoveryRepresentation.Create(
            fallback["label"]?.GetValue<string>() ?? "Plug-in content",
            fallback["plainText"]?.GetValue<string>(),
            Guid.TryParse(fallback["previewAssetId"]?.GetValue<string>(), out var id) ? id : null,
            ParseExtensionData(extensionData));
    }

}
