using System.Collections.Immutable;

namespace MERD.Domain.Blocks;

public sealed record PluginBlock : DocumentBlock
{
    internal PluginBlock() { }

    public override BlockKind Kind => BlockKind.Plugin;
    public string PluginId { get; internal init; } = string.Empty;
    public string TypeId { get; internal init; } = string.Empty;
    public int SchemaVersion { get; internal init; } = 1;
    public PluginPayload Data { get; internal init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; internal init; } = [];
    public PluginContentFallback? Fallback { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }
}

public sealed record PluginInlineContent
{
    internal PluginInlineContent() { }

    public string PluginId { get; internal init; } = string.Empty;
    public string TypeId { get; internal init; } = string.Empty;
    public int SchemaVersion { get; internal init; } = 1;
    public PluginPayload Data { get; internal init; } = PluginPayload.EmptyObject;
    public ImmutableArray<Guid> AssetIds { get; internal init; } = [];
    public PluginContentFallback? Fallback { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }
}

public sealed record PluginContentFallback
{
    internal PluginContentFallback() { }

    public string Label { get; internal init; } = "Plug-in content";
    public string? PlainText { get; internal init; }
    public Guid? PreviewAssetId { get; internal init; }
    public PluginPayload? ExtensionData { get; internal init; }
}
