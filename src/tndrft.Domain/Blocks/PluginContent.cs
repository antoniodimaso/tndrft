using System.Collections.Immutable;

namespace tndrft.Domain.Blocks;

public sealed record PluginBlock : DocumentBlock
{
    internal PluginBlock() { }

    public override BlockKind Kind => BlockKind.Plugin;
    public string PluginId { get; internal init; } = string.Empty;
    public string TypeId { get; internal init; } = string.Empty;
    public int SchemaVersion { get; internal init; } = 1;
    public PluginPayload Data { get; internal init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; internal init; } = [];
    public PluginRecoveryRepresentation? RecoveryRepresentation { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }

    public static PluginBlock Create(
        Guid id,
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginPayload data,
        IEnumerable<Guid>? assetIds = null,
        PluginRecoveryRepresentation? recoveryRepresentation = null,
        PluginPayload? extensionData = null)
    {
        if (id == Guid.Empty) throw new ArgumentException("The block identifier cannot be empty.", nameof(id));
        ValidateIdentity(pluginId, typeId, schemaVersion, data);
        return new PluginBlock
        {
            Id = id,
            PluginId = pluginId,
            TypeId = typeId,
            SchemaVersion = schemaVersion,
            Data = data,
            AssetIds = (assetIds ?? []).ToImmutableArray(),
            RecoveryRepresentation = recoveryRepresentation,
            ExtensionData = extensionData
        };
    }

    public PluginBlock WithPayload(PluginPayload data, int schemaVersion)
        => Create(Id, PluginId, TypeId, schemaVersion, data, AssetIds, RecoveryRepresentation, ExtensionData);
    public PluginBlock WithIdentity(Guid id, string pluginId, string typeId, int schemaVersion)
        => Create(id, pluginId, typeId, schemaVersion, Data, AssetIds, RecoveryRepresentation, ExtensionData);
    public PluginBlock WithContent(
        PluginPayload data,
        IEnumerable<Guid> assetIds,
        PluginRecoveryRepresentation? recoveryRepresentation,
        PluginPayload? extensionData)
        => Create(Id, PluginId, TypeId, SchemaVersion, data, assetIds, recoveryRepresentation, extensionData);

    public static PluginBlock Create(
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginPayload data,
        IEnumerable<Guid>? assetIds = null,
        PluginRecoveryRepresentation? recoveryRepresentation = null,
        PluginPayload? extensionData = null)
        => Create(Guid.NewGuid(), pluginId, typeId, schemaVersion, data, assetIds, recoveryRepresentation, extensionData);

    internal static void ValidateIdentity(string pluginId, string typeId, int schemaVersion, PluginPayload data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeId);
        ArgumentOutOfRangeException.ThrowIfLessThan(schemaVersion, 1);
        ArgumentNullException.ThrowIfNull(data);
    }
}

public sealed record PluginInlineContent
{
    internal PluginInlineContent() { }

    public string PluginId { get; internal init; } = string.Empty;
    public string TypeId { get; internal init; } = string.Empty;
    public int SchemaVersion { get; internal init; } = 1;
    public PluginPayload Data { get; internal init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; internal init; } = [];
    public PluginRecoveryRepresentation? RecoveryRepresentation { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }

    public static PluginInlineContent Create(
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginPayload data,
        IEnumerable<Guid>? assetIds = null,
        PluginRecoveryRepresentation? recoveryRepresentation = null,
        PluginPayload? extensionData = null)
    {
        PluginBlock.ValidateIdentity(pluginId, typeId, schemaVersion, data);
        return new PluginInlineContent
        {
            PluginId = pluginId,
            TypeId = typeId,
            SchemaVersion = schemaVersion,
            Data = data,
            AssetIds = (assetIds ?? []).ToImmutableArray(),
            RecoveryRepresentation = recoveryRepresentation,
            ExtensionData = extensionData
        };
    }

    public PluginInlineContent WithPayload(PluginPayload data, int schemaVersion)
        => Create(PluginId, TypeId, schemaVersion, data, AssetIds, RecoveryRepresentation, ExtensionData);
    public PluginInlineContent WithIdentity(string pluginId, string typeId, int schemaVersion)
        => Create(pluginId, typeId, schemaVersion, Data, AssetIds, RecoveryRepresentation, ExtensionData);
    public PluginInlineContent WithContent(
        PluginPayload data,
        IEnumerable<Guid> assetIds,
        PluginRecoveryRepresentation? recoveryRepresentation,
        PluginPayload? extensionData)
        => Create(PluginId, TypeId, SchemaVersion, data, assetIds, recoveryRepresentation, extensionData);
}

public sealed record PluginRecoveryRepresentation
{
    internal PluginRecoveryRepresentation() { }

    public string Label { get; internal init; } = "Plug-in content";
    public string? PlainText { get; internal init; }
    public Guid? PreviewAssetId { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }

    public static PluginRecoveryRepresentation Create(
        string label,
        string? plainText = null,
        Guid? previewAssetId = null,
        PluginPayload? extensionData = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return new PluginRecoveryRepresentation
        {
            Label = label,
            PlainText = plainText,
            PreviewAssetId = previewAssetId,
            ExtensionData = extensionData
        };
    }
}
