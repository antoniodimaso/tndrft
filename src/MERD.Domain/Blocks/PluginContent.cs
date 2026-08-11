using System.Collections.Immutable;
using MERD.Plugin.SDK;

namespace MERD.Domain.Blocks;

public sealed record PluginBlock : DocumentBlock
{
    public override BlockKind Kind => BlockKind.Plugin;
    public string PluginId { get; init; } = string.Empty;
    public string TypeId { get; init; } = string.Empty;
    public int SchemaVersion { get; init; } = 1;
    public PluginPayload Data { get; init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; init; } = [];
    public PluginContentFallback? Fallback { get; init; }
    public PluginPayload? ExtensionData { get; init; }
}

public sealed record PluginInlineContent
{
    public string PluginId { get; init; } = string.Empty;
    public string TypeId { get; init; } = string.Empty;
    public int SchemaVersion { get; init; } = 1;
    public PluginPayload Data { get; init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; init; } = [];
    public PluginContentFallback? Fallback { get; init; }
    public PluginPayload? ExtensionData { get; init; }
}

public sealed record PluginContentFallback
{
    public string Label { get; init; } = "Plug-in content";
    public string? PlainText { get; init; }
    public Guid? PreviewAssetId { get; init; }
    public PluginPayload? ExtensionData { get; init; }
}
